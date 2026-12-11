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

test('Windows bridge rejects broad extension origins and reads bounded byte bodies', () => {
  const source = fs.readFileSync(path.join(__dirname, '../../src/Program.cs'), 'utf8');
  assert.match(source, /origin\.Equals\("chrome-extension:\/\/" \+ BrowserInstaller\.ExtensionId/);
  assert.doesNotMatch(source, /origin\.StartsWith\("chrome-extension:\/\//);
  assert.match(source, /requestBody = ReadBridgeBody\(input, contentLength\)/);
  assert.match(source, /new UTF8Encoding\(false, true\)\.GetString\(bytes\)/);
  assert.match(source, /contentLength > MaxBridgeBodyBytes/);
  assert.match(source, /if \(hasTransferEncoding\)/);
  assert.match(source, /client\.ReceiveTimeout = 10000/);
});

test('Windows bridge helper behavior: UTF-8, truncation, header limits and origin allowlist', { skip: process.platform !== 'win32' }, () => {
  const source = fs.readFileSync(path.join(__dirname, '../../src/Program.cs'), 'utf8');
  const start = source.indexOf('private const int MaxBridgeHeaderBytes');
  const end = source.indexOf('private void ProcessClient(object obj)', start);
  const originStart = source.indexOf('private static bool IsTrustedOrigin(string origin)');
  const originEnd = source.indexOf('private void SendHeaders(', originStart);
  assert.ok(start >= 0 && end > start && originStart >= 0 && originEnd > originStart);
  const id = /public const string ExtensionId = "([a-p]{32})"/.exec(source);
  assert.ok(id);
  const helpers = 'using System; using System.IO; using System.Text; ' +
    'public static class BrowserInstaller { public const string ExtensionId = "' + id[1] + '"; } ' +
    'public static class BridgeFixture { ' + source.slice(start, end) + source.slice(originStart, originEnd) +
    'public static string Body(byte[] bytes, int length) { return ReadBridgeBody(new MemoryStream(bytes), length); } ' +
    'public static string Line(byte[] bytes, int remaining) { return ReadBridgeLine(new MemoryStream(bytes), ref remaining); } ' +
    'public static bool Origin(string value) { return IsTrustedOrigin(value); } }';
  const script = "$ErrorActionPreference = 'Stop'\n" +
    "Add-Type -TypeDefinition @'\n" + helpers + "\n'@\n" +
    "$value = [string][char]0x0645 + [char]0x0644 + [char]0x0641 + '.bin'\n" +
    "$bytes = [Text.Encoding]::UTF8.GetBytes($value)\n" +
    "if ([BridgeFixture]::Body($bytes,$bytes.Length) -cne $value) { throw 'UTF8 mismatch' }\n" +
    "$failed=$false; try { [void][BridgeFixture]::Body($bytes,($bytes.Length+1)) } catch { $failed=$true }; if (!$failed) { throw 'Truncated body accepted' }\n" +
    "$failed=$false; try { [void][BridgeFixture]::Body([byte[]]@(255),1) } catch { $failed=$true }; if (!$failed) { throw 'Invalid UTF8 accepted' }\n" +
    "$failed=$false; try { [void][BridgeFixture]::Line([Text.Encoding]::ASCII.GetBytes('long'),2) } catch { $failed=$true }; if (!$failed) { throw 'Unbounded header' }\n" +
    "if (![BridgeFixture]::Origin('chrome-extension://" + id[1] + "')) { throw 'Official extension rejected' }\n" +
    "if ([BridgeFixture]::Origin('chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa')) { throw 'Unknown extension accepted' }\n" +
    "if ([BridgeFixture]::Origin('http://localhost:6802')) { throw 'Wrong local origin accepted' }\n" +
    "if (![BridgeFixture]::Origin('http://127.0.0.1:6801')) { throw 'Dashboard rejected' }\n";
  const run = require('node:child_process').spawnSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-EncodedCommand', Buffer.from(script, 'utf16le').toString('base64')], { encoding: 'utf8', timeout: 30000 });
  assert.equal(run.status, 0, run.error?.message || run.stderr || run.stdout);
});

test('browser cookies are fetched for the actual HTTPS destination only', async () => {
  const source = fs.readFileSync(path.join(__dirname, '../../extension/background.js'), 'utf8');
  const start = source.indexOf('async function getCookiesForUrl(');
  const end = source.indexOf('// 2. SYNTHESIZE', start);
  assert.ok(start >= 0 && end > start);
  const queried = [];
  const context = { URL, chrome: { cookies: { getAll: async ({ url }) => {
    queried.push(url);
    return [{ name: 'test', value: 'fixture' }];
  } } } };
  const get = require('node:vm').runInNewContext(source.slice(start, end) + '\ngetCookiesForUrl;', context);
  const destination = 'https://example.test/file?next=facebook.com';
  assert.equal(await get(destination, 'https://www.facebook.com/'), 'test=fixture');
  assert.deepEqual(queried, [destination]);
  assert.equal(await get('http://example.test/file'), '');
  assert.equal(await get('https://name:secret@example.test/file'), '');
  assert.equal(await get('not-a-url'), '');
  assert.equal(queried.length, 1);
});

test('Windows video cookie handling never creates a long-lived install-folder jar', () => {
  const source = fs.readFileSync(path.join(__dirname, '../../src/Program.cs'), 'utf8');
  assert.doesNotMatch(source, /Path\.Combine\(AppDir, "cookie_" \+/);
  assert.doesNotMatch(source, /--add-header[^\n]*Cookie:/i);
  assert.match(source, /security\.SetAccessRuleProtection\(true, false\)/);
  assert.match(source, /if \(cookieLease != null\) cookieLease\.Dispose\(\)/);
  assert.match(source, /if \(probeCookieLease != null\) probeCookieLease\.Dispose\(\)/);
  assert.match(source, /taskInfo\.VideoCookieJar = null;/);
  assert.match(source, /Authenticated video diagnostic omitted to protect session data/);
});

test('Windows cookie helper restricts host, creates private jar and removes it', { skip: process.platform !== 'win32' }, () => {
  const source = fs.readFileSync(path.join(__dirname, '../../src/Program.cs'), 'utf8');
  const start = source.indexOf('internal sealed class VideoCookieFile : IDisposable');
  const end = source.indexOf('public class YtTaskInfo', start);
  assert.ok(start >= 0 && end > start);
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'fluxget-cookie-fixture-'));
  try {
    const helpers = 'using System; using System.IO; using System.Text; using System.Linq; using System.Diagnostics; using System.Globalization; using System.Text.RegularExpressions; ' +
      source.slice(start, end).replace(
        'Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FastDownloader", "VideoCookieSessions")',
        'Environment.GetEnvironmentVariable("FLUXGET_COOKIE_TEST_ROOT")') +
      'public static class CookieFixture { public static string Jar(string url, string cookies) { return VideoCookieFile.BuildJar(url, cookies); } ' +
      'public static bool Same(string a, string b) { return VideoCookieFile.SameHttpsHost(a,b); } ' +
      'public static void Exercise(string jar) { string file; using (var lease = VideoCookieFile.Create(jar)) { file = lease.FilePath; ' +
      'if (File.ReadAllText(file) != jar) throw new Exception("Cookie jar mismatch"); ' +
      'if (!Directory.GetAccessControl(Path.GetDirectoryName(file)).AreAccessRulesProtected) throw new Exception("Inherited access not blocked"); } ' +
      'if (File.Exists(file) || Directory.Exists(Path.GetDirectoryName(file))) throw new Exception("Cookie lease not removed"); } }';
    assert.match(helpers, /return Environment.GetEnvironmentVariable\("FLUXGET_COOKIE_TEST_ROOT"\)/);
    const script = "$ErrorActionPreference = 'Stop'\n" +
      "Add-Type -TypeDefinition @'\n" + helpers + "\n'@\n" +
      "$jar = [CookieFixture]::Jar('https://www.example.test/file','test=fixture')\n" +
      "if (!$jar.Contains(\"www.example.test`tFALSE`t/`tTRUE`t0`ttest`tfixture\")) { throw 'Unexpected cookie scope' }\n" +
      "if ([CookieFixture]::Same('https://www.example.test','https://else.example.test')) { throw 'Cross-host cookie reuse' }\n" +
      "if (![CookieFixture]::Same('https://www.example.test/a','https://www.example.test/b')) { throw 'Same host rejected' }\n" +
      "$failed=$false; try { [void][CookieFixture]::Jar('http://example.test','test=fixture') } catch { $failed=$true }; if (!$failed) { throw 'Insecure target accepted' }\n" +
      "[CookieFixture]::Exercise($jar)\n";
    const run = require('node:child_process').spawnSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-EncodedCommand', Buffer.from(script, 'utf16le').toString('base64')], { encoding: 'utf8', timeout: 30000, env: { ...process.env, FLUXGET_COOKIE_TEST_ROOT: root } });
    assert.equal(run.status, 0, run.error?.message || run.stderr || run.stdout);
  } finally { fs.rmSync(root, { recursive: true, force: true }); }
});

test('extension only injects into HTTP(S) pages and does not expose inject.js', () => {
  const manifest = JSON.parse(fs.readFileSync(path.join(__dirname, '../../extension/manifest.json'), 'utf8'));
  assert.deepEqual(manifest.host_permissions, ['http://*/*', 'https://*/*']);
  for (const script of manifest.content_scripts) assert.deepEqual(script.matches, manifest.host_permissions);
  for (const resource of manifest.web_accessible_resources) {
    assert.deepEqual(resource.matches, manifest.host_permissions);
    assert.ok(!resource.resources.includes('inject.js'));
  }
  assert.ok(manifest.content_scripts.some(script => script.world === 'MAIN' && script.js.includes('inject.js')));
});

test('only the official extension popup can change settings or reload', () => {
  const source = fs.readFileSync(path.join(__dirname, '../../extension/background.js'), 'utf8');
  const start = source.indexOf('function isExtensionPopup(sender)');
  const end = source.indexOf('// In-memory cache', start);
  const reloadStart = source.indexOf('// Listen for explicit reload message');
  const reloadEnd = source.indexOf('sendHeartbeat();', reloadStart);
  assert.ok(start >= 0 && end > start && reloadStart >= 0 && reloadEnd > reloadStart);
  const handlers = [], writes = [];
  let reloads = 0;
  const id = 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa';
  const popup = 'chrome-extension://' + id + '/popup.html';
  const context = {
    chrome: {
      runtime: { id, getURL: file => 'chrome-extension://' + id + '/' + file, lastError: null,
        onMessage: { addListener: fn => handlers.push(fn) }, reload: () => { reloads++; } },
      storage: { local: { get: (defaults, cb) => cb(defaults), set: (data, cb) => { writes.push(JSON.stringify(data)); cb(); } } }
    },
    cachedAutoIntercept: true,
    setTimeout: fn => fn()
  };
  require('node:vm').runInNewContext(source.slice(start, end) + '\n' + source.slice(reloadStart, reloadEnd), context);
  assert.equal(handlers.length, 2);
  const call = (index, message, sender) => {
    let reply;
    handlers[index](message, sender, result => { reply = result; });
    return reply;
  };
  const settings = { type: 'FD_SET_SETTINGS', settings: { autoIntercept: false, unknown: 'discard' } };
  const page = { id, url: 'https://example.test/' };
  const trusted = { id, url: popup };
  assert.equal(call(0, settings, page).ok, false);
  assert.equal(call(0, settings, { id: 'other', url: popup }).ok, false);
  assert.equal(call(0, { type: 'FD_GET_SETTINGS' }, page).ok, false);
  assert.equal(call(1, { type: 'FD_RELOAD_EXTENSION' }, page).ok, false);
  assert.equal(writes.length, 0);
  assert.equal(reloads, 0);
  assert.equal(call(0, { type: 'FD_SET_SETTINGS', settings: { autoIntercept: 'false' } }, trusted).ok, false);
  assert.equal(call(0, settings, trusted).ok, true);
  assert.deepEqual(writes, ['{"autoIntercept":false}']);
  assert.equal(context.cachedAutoIntercept, false);
  assert.equal(call(1, { type: 'FD_RELOAD_EXTENSION' }, trusted).ok, true);
  assert.equal(reloads, 1);
});

test('native handoff does not send browser credentials through the dashboard HTTP port', () => {
  const source = fs.readFileSync(path.join(__dirname, '../../src/Program.cs'), 'utf8');
  const extension = fs.readFileSync(path.join(__dirname, '../../extension/background.js'), 'utf8');
  assert.match(source, /NativeHandoffPipe\.Send\(json\)/);
  assert.match(source, /WellKnownSidType\.NetworkSid/);
  assert.match(source, /PipeAccessRule\(identity\.User/);
  assert.match(source, /if \(urlPath == "\/api\/intercept"\)[\s\S]{0,240}SendHeaders\(writer, 403/);
  assert.doesNotMatch(extension, /fetch\(`\$\{FD_API_BASE\}\/api\/(?:intercept|probe)`/);
  const start = source.indexOf('private object GetPublicPendingDownloads()');
  const end = source.indexOf('private string HandleNativeIntercept', start);
  assert.ok(start >= 0 && end > start);
  assert.doesNotMatch(source.slice(start, end), /p\.(cookies|headers|userAgent|referer)\b/);
});

test('Windows current-user named pipe round trip and malformed frame rejection', { skip: process.platform !== 'win32' }, () => {
  const source = fs.readFileSync(path.join(__dirname, '../../src/Program.cs'), 'utf8');
  const start = source.indexOf('internal static class NativeHandoffPipe');
  const end = source.indexOf('public class HttpBridgeServer', start);
  assert.ok(start >= 0 && end > start);
  const helper = source.slice(start, end).replace('"FluxGet.Handoff.v1." + identity.User.Value', 'Environment.GetEnvironmentVariable("FLUXGET_PIPE_TEST_NAME")');
  assert.match(helper, /FLUXGET_PIPE_TEST_NAME/);
  const code = 'using System; using System.IO; using System.Text; using System.Diagnostics; using System.Threading; ' + helper +
    'public static class PipeFixture { public static void Exercise() { using (var server = NativeHandoffPipe.CreateServer()) { ' +
    'Exception failure = null; var thread = new Thread(delegate() { try { server.WaitForConnection(); ' +
    'string message = NativeHandoffPipe.ReadMessage(server, 5000); NativeHandoffPipe.WriteMessage(server, message, 5000); ' +
    '} catch(Exception ex) { failure = ex; } }); thread.IsBackground = true; thread.Start(); ' +
    'string input = "test-" + (char)0x0645 + (char)0x0644; if (NativeHandoffPipe.Send(input) != input) throw new Exception("Unicode mismatch"); ' +
    'if (!thread.Join(5000)) throw new Exception("Server did not complete"); if (failure != null) throw failure; } ' +
    'bool rejected = false; try { NativeHandoffPipe.ReadMessage(new MemoryStream(BitConverter.GetBytes(int.MaxValue)), 1000); } catch(IOException) { rejected = true; } ' +
    'if (!rejected) throw new Exception("Oversized frame accepted"); } }';
  const script = "$ErrorActionPreference = 'Stop'\nAdd-Type -TypeDefinition @'\n" + code + "\n'@\n[PipeFixture]::Exercise()\n";
  const run = require('node:child_process').spawnSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-EncodedCommand', Buffer.from(script, 'utf16le').toString('base64')], {
    encoding: 'utf8', timeout: 45000, env: { ...process.env, FLUXGET_PIPE_TEST_NAME: 'FluxGet.Test.' + require('node:crypto').randomUUID() }
  });
  assert.equal(run.status, 0, run.error?.message || run.stderr || run.stdout);
});

test('Windows updater ignores Android, prerelease, draft and incomplete releases', { skip: process.platform !== 'win32' }, () => {
  const source = fs.readFileSync(path.join(__dirname, '../../src/Program.cs'), 'utf8');
  const start = source.indexOf('private static Dictionary<string, object> SelectWindowsRelease(');
  const end = source.indexOf('private static Version ParseVersionSafe(', start);
  assert.ok(start >= 0 && end > start);
  const code = 'using System; using System.Collections.Generic; using System.Text.RegularExpressions; ' +
    'public static class ReleaseFixture { ' + source.slice(start, end) +
    'private static Dictionary<string, object> Release(string tag, bool preview, bool draft, bool complete) {' +
    'return new Dictionary<string, object> { {"tag_name",tag}, {"prerelease",preview}, {"draft",draft}, ' +
    '{"assets", complete ? new object[] { Asset("FastDownloader.exe"), Asset("fast-downloader-extension.zip"), Asset("fast-downloader-ui.zip") } : new object[] { Asset("FastDownloader.exe") }} }; } ' +
    'private static object Asset(string name) { return new Dictionary<string,object> { {"name",name} }; } ' +
    'public static void Exercise() { object[] list = { Release("android-v9.0.0-alpha.3",true,false,true), ' +
    'Release("v0.1.31",false,false,true), Release("v0.1.40",true,false,true), Release("v0.1.50",false,true,true), ' +
    'Release("v0.1.32",false,false,true), Release("v0.1.60",false,false,false) }; ' +
    'var selected = SelectWindowsRelease(list); if (selected == null || (string)selected["tag_name"] != "v0.1.32") throw new Exception("Incorrect Windows release"); } }';
  const script = "$ErrorActionPreference = 'Stop'\nAdd-Type -TypeDefinition @'\n" + code + "\n'@\n[ReleaseFixture]::Exercise()\n";
  const run = require('node:child_process').spawnSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-EncodedCommand', Buffer.from(script, 'utf16le').toString('base64')], { encoding: 'utf8', timeout: 30000 });
  assert.equal(run.status, 0, run.error?.message || run.stderr || run.stdout);
});
