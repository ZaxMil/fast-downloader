'use strict';
const fs = require('fs');
const vm = require('vm');
const assert = require('assert').strict;
const html = fs.readFileSync('ui/index.html','utf8').replace(/\r\n/g,'\n');
const cs = fs.readFileSync('src/Program.cs','utf8');
const ps = fs.readFileSync('scripts/apply-update.ps1','utf8');
const bootstrap = fs.readFileSync('scripts/bootstrap-inplace-update.ps1','utf8');
const mediaButton = fs.readFileSync('extension/content.js','utf8');
const mediaButtonCss = fs.readFileSync('extension/content.css','utf8');
const extensionPopup = fs.readFileSync('extension/popup.html','utf8');
const extensionPopupJs = fs.readFileSync('extension/popup.js','utf8');
const start = html.indexOf('    function showInstallStage(install) {');
const end = html.indexOf('    function updateHeaderUpdatePill(', start);
assert(start !== -1 && end > start);
const nodes = new Map();
const doc = {getElementById(id) {
  if (!nodes.has(id)) nodes.set(id, {
    textContent:'', title:'', disabled:false,
    style:{display:'none',width:'',color:''},
    classList:{toggle(name,on){this[name]=on}}
  });
  return nodes.get(id);
}};
let headerState = null;
const ctx = vm.createContext({document:doc, updateHeaderUpdatePill:(...args)=>{headerState=args;}, Number, Math});
vm.runInContext(html.slice(start,end), ctx);
const app = {currentVersion:'0.1.11',latestVersion:'0.1.12',updateAvailable:true,releaseNotes:'Reliability fixes'};
ctx.applyUpdateStatusToUI({app, installation:{status:'downloading',message:'Downloading UI.zip',progress:55},ytdlp:{currentVersion:'2026.10.26',latestVersion:'2026.10.26',updateAvailable:false},settings:{}});
assert.equal(nodes.get('updateProgressTrack').style.display,'block');
assert.equal(nodes.get('updateProgressFill').style.width,'55%');
assert.equal(nodes.get('btnApplyAppUpdate').disabled,true);
assert.equal(nodes.get('btnUpdateYtdlp').disabled,true);
assert.equal(nodes.get('btnUpdateYtdlp').textContent,'Up to date');
assert.equal(nodes.get('appUpdateBadge').textContent,'Update available');
ctx.applyUpdateStatusToUI({app,installation:{status:'failed',message:'Cannot close old process'},ytdlp:{currentVersion:'2026.10.26',latestVersion:'2026.11.01',updateAvailable:true},settings:{}});
assert.equal(nodes.get('btnUpdateFallback').style.display,'block');
assert.equal(nodes.get('btnApplyAppUpdate').disabled,false);
assert.equal(nodes.get('btnUpdateYtdlp').disabled,false);
assert.equal(nodes.get('btnUpdateYtdlp').classList['btn-primary'],true);
assert.match(nodes.get('updateInstallState').textContent,/Cannot close old process/);
ctx.applyUpdateStatusToUI({app:{currentVersion:'0.1.12',latestVersion:'0.1.12',updateAvailable:false},installation:{status:'success',message:'Installed v0.1.12'},ytdlp:{currentVersion:'2026.11.01',latestVersion:'2026.11.01',updateAvailable:false},settings:{}});
assert.equal(nodes.get('appUpdateBadge').textContent,'Up to date');
assert.equal(nodes.get('appUpdateDetails').style.display,'none');
assert.equal(nodes.get('btnUpdateYtdlp').disabled,true);
assert(cs.includes('DownloadAssetWithResume('),'Updater must resume downloads');
assert(cs.includes('VerifyReleaseHashes(releaseHashes, packages)'),'Updater must verify SHA256');
assert(cs.includes('ReadInstalledAssetHashes()'),'Updater must remember verified installed components');
assert.match(cs, /if \(downloadExtension\) packages\.Add/, 'Unchanged extension package should not be downloaded');
assert.match(cs, /if \(downloadUi\) packages\.Add/, 'Unchanged UI package should not be downloaded');
assert.match(cs, /ReadInstalledTreeHashes\(\)/, 'Cached asset hashes are checked against the installed component files');
assert.match(cs, /ComputeDirectoryHash\(/, 'Installed component integrity is rechecked before skipping downloads');
assert.match(ps, /AssetStateFile/, 'Verified component fingerprints should be committed after restart');
assert.match(ps, /single-instance guard/, 'A verified already-running new instance is accepted safely');
assert.doesNotMatch(ps, /Port 6801 is held by PID \$owner, not the newly started FastDownloader PID/, 'A transient listener mismatch must not fail before API identity verification');
assert.match(ps, /Get-TreeFingerprint/, 'Installed component fingerprints are recorded after update');
assert.match(mediaButton, /fd-quick-menu/, 'In-page button exposes a dropdown menu');
assert.match(mediaButton, /videoButtonActions/, 'In-page menu reads customizable action choices');
assert.match(mediaButtonCss, /width: 30px !important/, 'In-page primary action is a compact icon');
assert.match(mediaButtonCss, /\.fd-quick-menu \{/, 'Dropdown has its own compact overlay');
assert.match(extensionPopup, /data-quick-action="speed"/, 'Speed controls can be enabled in extension settings');
assert.match(extensionPopupJs, /videoButtonActions: defaultQuickActions/, 'Extension settings persist the user menu choices');
assert(cs.includes('QueueAppUpdate(out string message)'),'HTTP updater should not block for file transfers');
assert.match(cs, /QueueAppUpdate\(out autoUpdateMessage\)/, 'Automatic app updates must install, not only notify');
assert.match(cs, /TimeSpan\.FromMinutes\(30\)/, 'Automatic release checks and retry backoff must be bounded');
assert.match(cs, /HasActiveDownloads\(out activeReason\)/, 'Automatic installs must wait for active transfers');
assert.match(cs, /SetBridgeStopAction\(bridge\.Stop\)/, 'App update must explicitly stop the local API bridge');
assert.match(cs, /stopBridgeForUpdate\(\)/, 'Update handoff must release the bridge before exiting');

assert.match(cs, /CurrentAppVersion = "0\.1\.32"/, 'Version bump is required for installed app updates');
assert.match(cs, /this\.CachedYtDlpVersion = "Not checked";/, 'No yt-dlp binary executed on startup');
assert.match(cs, /this\.CachedAria2Version = "Not checked";/, 'No aria2 version process during startup');
assert.match(cs, /var res = UpdateYtDlp\(false\);/, 'Automatic engine updates must check upstream version first');
assert.match(cs, /public void RefreshInstalledEngineVersions\(\)/, 'Manual version refresh exists');
assert.match(cs, /updateManager\.RefreshInstalledEngineVersions\(\);/, 'Manual update check refreshes versions');
assert.match(cs, /string stagedVersion = ReadYtDlpVersionAtPath\(stage\)/, 'Staged binary is executed for version validation before installation');
assert.doesNotMatch(cs, /this\.CachedYtDlpVersion = GetYtDlpVersion\(\);/, 'No synchronous Python unpack on constructor');

assert(cs.includes('dict["installation"] = ReadInstallStatus()'),'UI needs helper status after restart');
assert(ps.includes('Stop-Process -Id $TargetPid -Force'),'Updater may terminate only the verified hung parent');
assert(ps.includes('[IO.Path]::GetFullPath($actualPath)'),'Verify process path before force stopping');
assert.match(cs, /appInfo\["processId"\] = Process\.GetCurrentProcess\(\)\.Id/, 'API must expose process identity');
assert.match(ps, /Confirm-UpdatedApp \$started\.Id/, 'Helper must verify the newly launched process');
assert.match(ps, /\$reportedPid -eq \$newPid/, 'Restart must reject a stale API process');
assert.match(ps, /\$runningVersion -eq \$ExpectedVersion/, 'Restart must verify version and PID');
assert.match(ps, /Wait-BridgeRelease/, 'Update must check port ownership before replacement');
assert.match(ps, /Assert-UpdateBinaryVersion/, 'Executable version must be validated before installation');
assert.match(ps, /RestartTimeoutSeconds = 120/, 'Allow real first-start latency with finite timeout');
assert.match(ps, /Get-BridgeOwner/, 'Process-aware port diagnostics required');
assert.match(ps, /TCP table still reports stopped target PID/, 'Stale listener rows must not block a verified restart');
assert.match(ps, /Last listener: \$lastOwnerDescription/, 'Port failures must record the last owner');
assert.match(ps, /Restore-OldVersion/, 'Failed upgrade must preserve rollback');
assert.match(cs, /Active file downloads detected/, 'Active downloads must block shutdown');
assert.match(cs, /Active video download detected/, 'Video processing must block shutdown');
assert.match(html, /stage\.status === 'success' && installed === expected/, 'UI must not signal success before the helper verifies restart');
assert(!ps.includes('Get-Process FastDownloader | Stop-Process'),'Never terminate all processes by name');
assert.match(bootstrap, /Get-VerifiedReleaseAsset/, 'Recovery bootstrap must verify release asset hashes');
assert.match(bootstrap, /api\/tasks/, 'Recovery bootstrap must refuse active downloads');
assert.match(bootstrap, /apply-update\.ps1/, 'Recovery bootstrap must use the verified in-place updater');

assert.match(cs, /CurrentAppVersion = "0\.1\.32"/, 'Updater release version is advanced');
const cookieStart = cs.indexOf('internal sealed class VideoCookieFile : IDisposable');
const cookieEnd = cs.indexOf('public class YtTaskInfo', cookieStart);
assert(cookieStart >= 0 && cookieEnd > cookieStart, 'Scoped yt-dlp cookie helper must exist');
const cookieExport = cs.slice(cookieStart, cookieEnd);
assert.match(cookieExport, /new StreamWriter\(file, new UTF8Encoding\(false\)\)/, 'yt-dlp cookie files must be UTF-8 without a BOM');
assert.doesNotMatch(cookieExport, /Encoding\.UTF8\)/, 'Do not write a BOM into Netscape cookie files');
assert.match(cookieExport, /FileMode\.CreateNew/, 'Cookie files must use fresh paths');
assert.match(cs, /if \(cookieLease != null\) cookieLease\.Dispose\(\)/, 'Download cookie lease must be cleaned up');
assert.match(cs, /if \(probeCookieLease != null\) probeCookieLease\.Dispose\(\)/, 'Probe cookie lease must be cleaned up');

const dashboardLauncher = cs.slice(cs.indexOf('public static void LaunchDashboard(string appDir)'), cs.indexOf('private void CheckSchedulerTick()'));
assert.match(dashboardLauncher, /FileName = browser/, 'Dashboard launches a standalone browser app host');
assert.match(dashboardLauncher, /--app=/, 'Dashboard opens without tabs or a URL bar');
assert.match(dashboardLauncher, /UseShellExecute = false/, 'Do not open a tab through the URL association');
assert.doesNotMatch(dashboardLauncher, /FileName = dashboardUrl|--user-data-dir=/, 'Never launch a tab or override the browser profile');
assert.match(cs, /class WindowsSafeFileName/, 'Native dialog must normalize browser titles before saving');
assert.match(cs, /class NativeDialogTheme/, 'Native dialogs must honor dashboard theme');
assert.match(cs, /NativeDialogTheme.Read\(\)/, 'Download form reads shared theme');
assert.match(cs, /WindowsSafeFileName.Normalize\(initialName\)/, 'Pre-fill must contain Windows-safe filename');
assert.match(cs, /WindowsSafeFileName.Normalize\(original\)/, 'Edits must be normalized before transfer');
assert.match(cs, /Unsupported Windows characters/, 'Show inline filename advice');
assert.match(cs, /"light" \|\| value == "zaxcore"/, 'Allowed theme settings');
assert.match(cs, /urlPath == "\/api\/preferences\/theme" && method == "POST"/, 'Theme sync endpoint');
assert.doesNotMatch(cs.slice(cs.indexOf('public class DownloadConfirmDialog : Form'), cs.indexOf('public class UnifiedTaskInfo')), /MessageBox.Show\(this, "Enter a valid file name"/, 'No blocking system warning for video titles');
assert.match(html, /fetch\(API_BASE \+ '\/api\/preferences\/theme'/, 'Browser theme synced to native dialog');

assert.match(ps, /\[switch\]\$RestartOnly/, 'Restart-only mode uses the same verified process helper');
assert.match(ps, /if \(\$RestartOnly\)[\s\S]*?Wait-BridgeRelease[\s\S]*?Confirm-UpdatedApp/, 'Restart-only must wait for port release and verify the restarted PID');
assert.match(ps, /Wait-BridgeRelease\s*\}/, 'Rollback waits for the failed process to release the bridge');
assert.match(ps, /Confirm-RestoredApp/, 'Rollback verifies the restored app responds');
assert.match(cs, /RestartOnly -TargetPid/, 'Manual restart delegates to the verified helper');
assert.match(cs, /IsAppUpdateInProgress/, 'Manual restart is blocked during an app update');
assert.match(cs, /GetActiveAriaTasks\(\)/, 'Manual restart preserves active file downloads');
assert.match(cs, /ReportRestartStatus\("failed"/, 'Manual restart launch errors are reported instead of swallowed');

// Regression: apply-update.ps1 distinguishes live competing listeners (-1) from transient dead-PID overlap (-3) with bounded retries
assert.match(ps, /\$liveIds\.Count -gt 1/, 'Get-BridgeOwner must check live PIDs before declaring ambiguous listeners');
assert.match(ps, /return -3/, 'Get-BridgeOwner must distinguish transient dead-PID overlap');
assert.match(ps, /\$transientAmbiguousCount -ge 15/, 'Confirm-UpdatedApp must retry transient dead-PID overlap boundedly');

// Regression: UI applyAppUpdate shows reconnecting state on temporary API disconnect instead of stale 0%
const applyStart = html.indexOf('    async function applyAppUpdate() {');
const applyEnd = html.indexOf('    async function saveUpdateAutomationSettings()', applyStart);
assert(applyStart !== -1 && applyEnd > applyStart, 'applyAppUpdate must exist');
assert.match(html.slice(applyStart, applyEnd), /Reconnecting to updated application\.\.\./, 'UI must display reconnecting message on API disconnect');
assert.match(html.slice(applyStart, applyEnd), /AbortController/, 'UI status polling must use bounded fetch timeout');

(async () => {
  let pollCount = 0;
  const uiNodes = new Map();
  const uiDoc = {
    getElementById(id) {
      if (!uiNodes.has(id)) uiNodes.set(id, {
        textContent: '', disabled: false,
        style: { display: 'none', width: '', color: '' }
      });
      return uiNodes.get(id);
    }
  };
  const uiCtx = vm.createContext({
    document: uiDoc,
    API_BASE: 'http://127.0.0.1:6801',
    AbortController,
    setTimeout: (fn) => { fn(); return 0; },
    clearTimeout: () => {},
    Date,
    Number,
    Math,
    updateStatusCache: null,
    logToUpdateConsole: () => {},
    showToast: () => {},
    applyUpdateStatusToUI: (d) => {
      uiDoc.getElementById('updateInstallState').style.display = 'block';
      uiDoc.getElementById('updateInstallState').textContent = d.installation.message;
      uiDoc.getElementById('updateProgressTrack').style.display = 'block';
      uiDoc.getElementById('updateProgressFill').style.width = d.installation.progress + '%';
    },
    window: { location: { reload: () => {} } },
    fetch: async (url) => {
      if (url.endsWith('/api/update/app')) {
        return { ok: true, json: async () => ({ ok: true, targetVersion: '0.1.30' }) };
      }
      pollCount++;
      if (pollCount === 1) {
        return {
          ok: true,
          json: async () => ({
            app: { currentVersion: '0.1.29' },
            installation: { status: 'downloading', message: 'Downloading FastDownloader.exe (0%)', progress: 0 }
          })
        };
      }
      if (pollCount === 2) {
        throw new Error('Failed to fetch');
      }
      return {
        ok: true,
        json: async () => ({
          app: { currentVersion: '0.1.30' },
          installation: { status: 'success', message: 'Verified', expectedVersion: '0.1.30' }
        })
      };
    }
  });
  vm.runInContext(html.slice(applyStart, applyEnd), uiCtx);
  // Capture intermediate state right after poll 2 throws by wrapping applyAppUpdate check
  let sawReconnecting = false;
  const origFetch = uiCtx.fetch;
  pollCount = 0;
  uiCtx.fetch = async (url) => {
    if (pollCount === 2) {
      assert.equal(uiNodes.get('updateInstallState').textContent, 'Reconnecting to updated application...');
      assert.equal(uiNodes.get('updateProgressTrack').style.display, 'none');
      sawReconnecting = true;
    }
    return origFetch(url);
  };
  await uiCtx.applyAppUpdate();
  assert(sawReconnecting, 'UI must transition from 0% to Reconnecting state when API disconnects');
  console.log('PASS: smart updater and restart lifecycle, rollback, status, and cookie encoding');
})().catch((err) => { console.error(err); process.exit(1); });

{
  const start = html.indexOf('    // Keep legal acknowledgment versioned');
  const end = html.indexOf('    // MODAL HELPERS', start);
  assert.ok(start >= 0 && end > start, 'Legal notice helpers must exist');
  const elements = new Map(), saved = new Map(), listeners = {};
  const element = id => {
    if (!elements.has(id)) elements.set(id, {
      textContent: '', checked: false, disabled: false, hidden: false, open: false,
      showModal() { this.open = true; }, close() { this.open = false; },
      addEventListener(type, callback) { listeners[type] = callback; }
    });
    return elements.get(id);
  };
  const context = vm.createContext({currentLang:'en', document:{getElementById:element},
    closeAllMenus(){}, localStorage:{getItem:key=>saved.get(key), setItem:(key,value)=>saved.set(key,value)}});
  vm.runInContext(html.slice(start,end),context);
  context.initLegalNotice();
  assert.equal(element('legalNoticeDialog').open,true);
  assert.equal(element('legalAcceptButton').disabled,true);
  context.acceptLegalNotice();
  assert.equal(saved.size,0,'Unchecked notice must not be recorded');
  let prevented=false;
  listeners.cancel({preventDefault(){prevented=true;}});
  assert.ok(prevented,'Required notice must not be bypassed via Escape');
  context.declineLegalNotice();
  assert.equal(element('legalNoticeDialog').open,true);
  element('legalNoticeCheck').checked=true;
  context.acceptLegalNotice();
  assert.equal(element('legalNoticeDialog').open,false);
  assert.equal(saved.size,1);
  context.initLegalNotice();
  assert.equal(element('legalNoticeDialog').open,false,'Accepted version must not prompt again');
  context.currentLang='ar';
  context.showLegalNotice(false);
  assert.equal(element('legalNoticeDialog').dir,'rtl');
  assert.equal(element('legalAcceptanceControls').hidden,true);
  assert.equal(element('legalCloseButton').hidden,false);
  console.log('PASS: legal notice acknowledgment, decline, persistence, and Arabic review');
}

// Branding must remain a palette-only override, preserving semantic status colors.
{
  const paletteStart = html.indexOf('/* FluxGet brand palette');
  const paletteEnd = html.indexOf('</style>', paletteStart);
  assert.ok(paletteStart >= 0 && paletteEnd > paletteStart);
  const palette = html.slice(paletteStart,paletteEnd).replace(/\/\*[\s\S]*?\*\//g,'');
  const allowed = new Set(['background','color','border-color']);
  for (const block of palette.matchAll(/\{([^{}]*)\}/g)) {
    for (const declaration of block[1].split(';').map(s=>s.trim()).filter(Boolean)) {
      const property = declaration.split(':')[0].trim();
      assert.ok(property.startsWith('--flux-') || /^--(?:bg-|border-|text-|emerald|cyan|blue)/.test(property) || allowed.has(property), 'Unexpected branding property: '+property);
    }
  }
  assert.match(palette,/--flux-success:#087A50/);
  assert.match(palette,/--flux-success:#5AE2A5/);
  assert.match(palette,/\.progress-fill\.error[^{}]*\{[^{}]*var\(--rose\)/);
  assert.match(palette,/:root\[data-theme="light"\]/);
  assert.match(palette,/:root:not\(\[data-theme="light"\]\)/);
  console.log('PASS: FluxGet palette-only overrides and semantic colors');
}
