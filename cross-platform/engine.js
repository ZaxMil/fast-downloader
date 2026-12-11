'use strict';
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const crypto = require('node:crypto');
const { Transform } = require('node:stream');
const { pipeline } = require('node:stream/promises');
const { spawn, spawnSync } = require('node:child_process');

const MEDIA_HOSTS = /(^|\.)((youtube\.com)|(youtu\.be)|(facebook\.com)|(fb\.watch)|(instagram\.com)|(tiktok\.com)|(vimeo\.com)|(twitter\.com)|(x\.com))$/i;
const STATUSES = new Set(['waiting', 'paused', 'downloading', 'complete', 'error']);

function safeFilename(input) {
  const cleaned = String(input || '').normalize('NFC')
    .replace(/[<>:"/\\|?*\x00-\x1f]/g, '_')
    .replace(/^\.+/, '_').replace(/[. ]+$/g, '').slice(0, 180);
  return cleaned && cleaned !== '_' ? cleaned : 'download';
}
function defaultDataDir() {
  if (process.platform === 'win32') return path.join(process.env.LOCALAPPDATA || os.homedir(), 'FastDownloader', 'CrossPlatform');
  if (process.platform === 'darwin') return path.join(os.homedir(), 'Library', 'Application Support', 'FastDownloader');
  return path.join(process.env.XDG_STATE_HOME || path.join(os.homedir(), '.local', 'state'), 'fastdownloader');
}
function defaultDownloadsDir() { return path.join(os.homedir(), 'Downloads', 'FastDownloader'); }
function resolveBinary(name) {
  const binary = process.platform === 'win32' ? name + '.exe' : name;
  const folders = [process.resourcesPath && path.join(process.resourcesPath, 'bin'),
    path.join(__dirname, 'bin')].filter(Boolean);
  for (const folder of folders) {
    const bundled = path.join(folder, binary);
    if (fs.existsSync(bundled)) return bundled;
  }
  const candidate = process.env[name === 'yt-dlp' ? 'FASTDOWNLOADER_YTDLP' : 'FASTDOWNLOADER_ARIA2'];
  if (candidate && fs.existsSync(candidate)) return candidate;
  const probe = spawnSync(process.platform === 'win32' ? 'where' : 'which', [name], { encoding: 'utf8', timeout: 2000 });
  return probe.status === 0 ? name : null;
}
function isMediaUrl(raw) {
  try { return MEDIA_HOSTS.test(new URL(raw).hostname); } catch { return false; }
}
function validateUrl(raw) {
  const parsed = new URL(String(raw || '').trim());
  if (!['http:', 'https:'].includes(parsed.protocol) || parsed.username || parsed.password) {
    throw new Error('Only HTTP and HTTPS download links without embedded credentials are supported');
  }
  return parsed;
}
function suggestedName(url, gid) {
  let name;
  try { name = decodeURIComponent(path.posix.basename(url.pathname)); } catch { name = path.posix.basename(url.pathname); }
  return safeFilename(name && name !== '/' ? name : 'download-' + gid.slice(0, 8));
}
class DownloadManager {
  constructor(opts = {}) {
    this.dataDir = opts.dataDir || defaultDataDir();
    this.downloadsDir = opts.downloadsDir || defaultDownloadsDir();
    this.ytdlp = opts.ytdlp === undefined ? resolveBinary('yt-dlp') : opts.ytdlp;
    this.urlGuard = opts.urlGuard || null;
    this.maxFileBytes = opts.maxFileBytes || 0;
    this.tasks = new Map();
    this.active = new Map();
    this.saveTimer = null;
    fs.mkdirSync(this.dataDir, { recursive: true });
    fs.mkdirSync(this.downloadsDir, { recursive: true });
    this.stateFile = path.join(this.dataDir, 'tasks.json');
    this.load();
  }
  load() {
    try {
      const saved = JSON.parse(fs.readFileSync(this.stateFile, 'utf8'));
      if (!Array.isArray(saved.tasks)) return;
      for (const task of saved.tasks) {
        if (!task || !task.gid || !task.url || !task.filePath) continue;
        if (!path.resolve(task.filePath).startsWith(path.resolve(this.downloadsDir) + path.sep)) continue;
        task.status = task.status === 'complete' ? 'complete' : 'paused';
        task.downloadSpeed = 0;
        task.eta = 0;
        this.tasks.set(task.gid, task);
      }
    } catch (err) {
      if (err.code !== 'ENOENT') process.stderr.write('Cannot load saved tasks: ' + err.message + '\n');
    }
  }
  save(strict = false) {
    if (this.saveTimer) clearTimeout(this.saveTimer);
    this.saveTimer = null;
    const tmp = this.stateFile + '.tmp';
    try {
      fs.writeFileSync(tmp, JSON.stringify({ version: 1, tasks: [...this.tasks.values()] }, null, 2), { mode: 0o600 });
      fs.renameSync(tmp, this.stateFile);
    } catch (err) { process.stderr.write('Cannot save tasks: ' + err.message + '\n'); if (strict) throw err; }
  }
  scheduleSave() {
    if (!this.saveTimer) {
      this.saveTimer = setTimeout(() => this.save(), 900);
      this.saveTimer.unref();
    }
  }
  list() { return [...this.tasks.values()].sort((a, b) => b.dateAdded.localeCompare(a.dateAdded)); }
  add(data) {
    const url = validateUrl(data.url);
    const gid = crypto.randomUUID();
    const media = data.type === 'video' || isMediaUrl(url.href);
    const engine = media ? 'yt-dlp' : 'http';
    const initialName = media && !data.filename ? 'Media ' + gid.slice(0, 8) : suggestedName(url, gid);
    let name = safeFilename(data.filename || initialName);
    let filePath = path.join(this.downloadsDir, name);
    let suffix = 2;
    while (fs.existsSync(filePath) || [...this.tasks.values()].some(t => t.filePath === filePath)) {
      const ext = path.extname(name);
      filePath = path.join(this.downloadsDir, name.slice(0, name.length - ext.length) + ' (' + suffix++ + ')' + ext);
    }
    name = path.basename(filePath);
    const task = {
      gid, name, url: url.href, engine, status: 'paused', totalLength: 0,
      completedLength: 0, downloadSpeed: 0, connections: 0, progress: 0,
      eta: 0, filePath, dateAdded: new Date().toISOString(), dateFinished: null,
      quality: ['480','720','1080'].includes(String(data.quality)) ? String(data.quality) : 'best'
    };
    this.tasks.set(gid, task);
    this.save();
    if (data.startNow !== false) this.resume(gid);
    return task;
  }
  resume(gid) {
    const task = this.tasks.get(gid);
    if (!task) throw new Error('Download task not found');
    if (task.status === 'complete') return task;
    if (this.active.has(gid)) {
      // Resume is idempotent while the current transfer is healthy.
      // Queue a restart only if pause already aborted the active job.
      const job = this.active.get(gid);
      if (job.controller.signal.aborted) job.restartAfterStop = true;
      return task;
    }
    task.status = 'downloading';
    task.error = '';
    task.dateFinished = null;
    const controller = new AbortController();
    this.active.set(gid, { controller, child: null });
    this.scheduleSave();
    const work = task.engine === 'yt-dlp' ? this.runMedia(task, controller.signal) : this.runHttp(task, controller.signal);
    work.then(() => {
      if (this.tasks.has(gid) && task.status === 'downloading') {
        task.status = 'complete';
        task.progress = 100;
        task.dateFinished = new Date().toISOString();
      }
    }).catch(err => {
      if (this.tasks.has(gid) && task.status === 'downloading') {
        task.status = 'error';
        task.error = err.message;
      }
    }).finally(() => {
      const previous = this.active.get(gid);
      this.active.delete(gid);
      task.downloadSpeed = 0;
      task.eta = 0;
      this.save();
      if (previous && previous.restartAfterStop && this.tasks.has(gid)) this.resume(gid);
    });
    return task;
  }
  pause(gid) {
    const task = this.tasks.get(gid);
    if (!task) throw new Error('Download task not found');
    if (task.status === 'complete') return;
    task.status = 'paused';
    const job = this.active.get(gid);
    if (job) {
      job.restartAfterStop = false;
      job.controller.abort();
      if (job.child && !job.child.killed) job.child.kill();
    }
    this.scheduleSave();
  }
  action(gid, action) {
    if (action === 'pauseAll' || action === 'resumeAll') {
      for (const t of this.tasks.values()) {
        if (action === 'pauseAll' && t.status === 'downloading') this.pause(t.gid);
        if (action === 'resumeAll' && ['paused', 'error'].includes(t.status)) this.resume(t.gid);
      }
      return;
    }
    if (action === 'pause') return this.pause(gid);
    if (action === 'resume') return this.resume(gid);
    if (action === 'remove') {
      this.pause(gid);
      this.tasks.delete(gid);
      this.save();
      return;
    }
    throw new Error('Unsupported task action');
  }
  async runHttp(task, signal) {
    let offset = 0;
    try { offset = fs.statSync(task.filePath).size; } catch {}
    // Only resume a representation whose identity was recorded before writing bytes.
    // Weak or absent validators cannot prove that a partial file is still current.
    const isStrong = value => typeof value === 'string' && /^"[^"]*"$/.test(value);
    let canResume = offset > 0 && isStrong(task.resumeETag) && typeof task.resumeUrl === 'string';
    let url, response, append = false;
    for (let attempt = 0; attempt < 2; attempt++) {
      url = task.url;
      const headers = { 'Accept-Encoding': 'identity' };
      if (canResume) {
        headers.Range = 'bytes=' + offset + '-';
        headers['If-Range'] = task.resumeETag;
      }
      for (let hop = 0; hop < 6; hop++) {
        if (this.urlGuard) await this.urlGuard(url);
        response = await fetch(url, { signal, redirect: 'manual', headers });
        if (![301, 302, 303, 307, 308].includes(response.status)) break;
        const next = response.headers.get('location');
        if (response.body) await response.body.cancel();
        if (!next) throw new Error('Redirect without Location header');
        url = validateUrl(new URL(next, url).href).href;
      }
      if ([301, 302, 303, 307, 308].includes(response.status)) throw new Error('Too many redirects');
      if (canResume && (response.status === 206 || response.status === 416)) {
        const range = /^bytes (\d+)-(\d+)\/(\d+)$/.exec(response.headers.get('content-range') || '');
        const expected = Number(response.headers.get('content-length'));
        append = response.status === 206 && url === task.resumeUrl &&
          response.headers.get('etag') === task.resumeETag && range !== null &&
          Number(range[1]) === offset && Number(range[2]) === Number(range[3]) - 1 &&
          Number(range[2]) >= offset && expected === Number(range[2]) - offset + 1;
        if (!append) {
          if (response.body) await response.body.cancel();
          canResume = false;
          continue;
        }
      }
      break;
    }
    if (!response.ok) { if (response.body) await response.body.cancel(); throw new Error('HTTP ' + response.status); }
    if (!append && response.status !== 200) { if (response.body) await response.body.cancel(); throw new Error('Unexpected partial response'); }
    const encoding = response.headers.get('content-encoding');
    if (encoding && encoding.toLowerCase() !== 'identity') {
      if (response.body) await response.body.cancel();
      throw new Error('Server returned an unsupported content encoding');
    }
    if (!append) offset = 0;
    const length = Number(response.headers.get('content-length')) || 0;
    task.totalLength = length ? length + offset : 0;
    if (this.maxFileBytes && task.totalLength > this.maxFileBytes) {
      if (response.body) await response.body.cancel();
      throw new Error('File exceeds the server download size limit');
    }
    if (!append) {
      // Invalidate old bytes before persisting the new representation identity.
      // If persistence fails, do not write any bytes for the new representation.
      try {
        fs.closeSync(fs.openSync(task.filePath, 'w'));
        const etag = response.headers.get('etag');
        task.resumeETag = isStrong(etag) ? etag : null;
        task.resumeUrl = task.resumeETag ? url : null;
        this.save(true);
      } catch (err) {
        if (response.body) await response.body.cancel();
        throw err;
      }
    }
    task.completedLength = offset;
    task.connections = 1;
    task.progress = task.totalLength ? Math.min(100, Math.round(offset * 100 / task.totalLength)) : 0;
    let sampleTime = Date.now(), sampleBytes = offset;
    const meter = new Transform({
      transform: (chunk, encoding, callback) => {
        const next = task.completedLength + chunk.length;
        if (this.maxFileBytes && next > this.maxFileBytes) {
          callback(new Error('File exceeds the server download size limit'));
          return;
        }
        if (task.totalLength && next > task.totalLength) {
          callback(new Error('Response exceeds the expected download length'));
          return;
        }
        task.completedLength = next;
        const now = Date.now();
        if (now - sampleTime >= 400) {
          task.downloadSpeed = Math.max(0, Math.round((next - sampleBytes) * 1000 / (now - sampleTime)));
          sampleTime = now;
          sampleBytes = next;
          task.progress = task.totalLength ? Math.min(100, Math.round(next * 100 / task.totalLength)) : 0;
          task.eta = task.downloadSpeed && task.totalLength ? Math.max(0, Math.ceil((task.totalLength - next) / task.downloadSpeed)) : 0;
          this.scheduleSave();
        }
        callback(null, chunk);
      }
    });
    // Pipeline propagates write/close failures and tears down both ends on abort.
    // Completion is not reported until the destination has finished successfully.
    try {
      await pipeline(response.body, meter, fs.createWriteStream(task.filePath, { flags: append ? 'a' : 'w' }), { signal });
      if (task.totalLength && task.completedLength !== task.totalLength) throw new Error('Incomplete download');
    } finally {
      // Reconcile buffered byte counts with actual file contents after errors or pause.
      try { task.completedLength = fs.statSync(task.filePath).size; } catch { task.completedLength = 0; }
      task.progress = task.totalLength ? Math.min(100, Math.round(task.completedLength * 100 / task.totalLength)) : 0;
    }
  }

  async runMedia(task, signal) {
    if (!this.ytdlp) throw new Error('yt-dlp is not installed. Install yt-dlp to download supported videos.');
    const output = task.name.startsWith('Media ') ? '%(title).180B [%(id)s].%(ext)s' : task.name;
    const format = task.quality === 'best' ? 'bv*+ba/b' :
      'bv*[height<=' + task.quality + ']+ba/b[height<=' + task.quality + ']/b';
    const args = ['--newline', '--no-playlist', '--continue', '--no-overwrites', '--no-color',
      '--format', format,
      '--paths', this.downloadsDir, '--output', output,
      '--progress-template', 'download:%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.speed)s|%(progress.eta)s',
      '--print', 'after_move:filepath', '--', task.url];
    const child = spawn(this.ytdlp, args, { windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'] });
    const job = this.active.get(task.gid);
    if (job) job.child = child;
    if (signal.aborted) child.kill();
    let tail = '', last = '', outputBuffer = '';
    child.stdout.setEncoding('utf8');
    child.stderr.setEncoding('utf8');
    child.stdout.on('data', data => {
      outputBuffer += data;
      const lines = outputBuffer.split(/\r?\n/);
      outputBuffer = lines.pop().slice(-4000);
      for (const line of lines) {
        if (line.startsWith('download:')) {
          const [downloaded, total, speed, eta] = line.slice(9).split('|').map(Number);
          if (Number.isFinite(downloaded)) task.completedLength = downloaded;
          if (Number.isFinite(total)) task.totalLength = total;
          if (Number.isFinite(speed)) task.downloadSpeed = speed;
          if (Number.isFinite(eta)) task.eta = eta;
          task.progress = task.totalLength ? Math.round(100 * task.completedLength / task.totalLength) : 0;
          this.scheduleSave();
        } else if (path.isAbsolute(line.trim()) && line.trim().startsWith(this.downloadsDir + path.sep)) {
          last = line.trim();
        }
      }
    });
    child.stderr.on('data', data => { tail = (tail + data).slice(-1000); });
    const code = await new Promise((resolve, reject) => {
      child.on('error', reject);
      child.on('close', resolve);
    });
    if (signal.aborted) return;
    if (code !== 0) throw new Error(tail.trim() || 'yt-dlp exited with code ' + code);
    if (last && fs.existsSync(last)) {
      task.filePath = last;
      task.name = path.basename(last);
      task.completedLength = fs.statSync(last).size;
      task.totalLength = task.completedLength;
    }
  }
  stop() {
    // Cancel queued restarts as well as active transfers.
    for (const gid of this.active.keys()) if (this.tasks.has(gid)) this.pause(gid);
    this.save();
  }
}
module.exports = { DownloadManager, safeFilename, validateUrl, defaultDataDir, defaultDownloadsDir, resolveBinary };
