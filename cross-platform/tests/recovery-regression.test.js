'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const http = require('node:http');
const { DownloadManager } = require('../engine');

async function fixture(t, handler) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'fluxget-resume-'));
  const server = http.createServer(handler);
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  t.after(async () => {
    server.closeAllConnections();
    await new Promise(resolve => server.close(resolve));
    fs.rmSync(dir, { recursive: true, force: true });
  });
  const manager = new DownloadManager({ dataDir: path.join(dir, 'state'), downloadsDir: path.join(dir, 'downloads'), ytdlp: null });
  const url = 'http://127.0.0.1:' + server.address().port + '/file';
  const task = manager.add({ url, filename: 'file.bin', startNow: false });
  return { manager, task, url };
}

test('strong ETag resumes the same representation', async t => {
  const { manager, task, url } = await fixture(t, (req, res) => {
    assert.equal(req.headers.range, 'bytes=3-');
    assert.equal(req.headers['if-range'], '"v1"');
    res.writeHead(206, { ETag: '"v1"', 'Content-Range': 'bytes 3-5/6', 'Content-Length': 3 });
    res.end('def');
  });
  fs.writeFileSync(task.filePath, 'abc');
  task.resumeETag = '"v1"'; task.resumeUrl = url;
  await manager.runHttp(task, new AbortController().signal);
  assert.equal(fs.readFileSync(task.filePath, 'utf8'), 'abcdef');
});

test('legacy partial without identity restarts safely', async t => {
  const { manager, task } = await fixture(t, (req, res) => {
    assert.equal(req.headers.range, undefined);
    res.writeHead(200, { ETag: '"new"', 'Content-Length': 6 });
    res.end('uvwxyz');
  });
  fs.writeFileSync(task.filePath, 'abc');
  await manager.runHttp(task, new AbortController().signal);
  assert.equal(fs.readFileSync(task.filePath, 'utf8'), 'uvwxyz');
  assert.equal(task.resumeETag, '"new"');
});

test('misbehaving server returning changed ETag with 206 is restarted', async t => {
  let requests = 0;
  const { manager, task, url } = await fixture(t, (req, res) => {
    requests++;
    if (req.headers.range) {
      res.writeHead(206, { ETag: '"v2"', 'Content-Range': 'bytes 3-5/6', 'Content-Length': 3 });
      res.end('xyz');
    } else {
      res.writeHead(200, { ETag: '"v2"', 'Content-Length': 6 });
      res.end('uvwxyz');
    }
  });
  fs.writeFileSync(task.filePath, 'abc');
  task.resumeETag = '"v1"'; task.resumeUrl = url;
  await manager.runHttp(task, new AbortController().signal);
  assert.equal(requests, 2);
  assert.equal(fs.readFileSync(task.filePath, 'utf8'), 'uvwxyz');
});

test('Windows engine lifecycle cannot kill processes by executable name', () => {
  const source = fs.readFileSync(path.join(__dirname, '../../src/Program.cs'), 'utf8');
  const start = source.indexOf('public void StartAria2()');
  const stop = source.indexOf('// Browser events are asynchronous', start);
  assert.ok(start >= 0 && stop > start);
  const lifecycle = source.slice(start, stop);
  assert.doesNotMatch(lifecycle, /GetProcessesByName\s*\(/);
  assert.match(lifecycle, /ariaProcess\.Kill\(\)/);
});
