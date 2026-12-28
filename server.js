const http = require('http');
const fs = require('fs');
const path = require('path');
const { spawn, exec, execFile } = require('child_process');

const ROOT = __dirname;
const PUBLIC_DIR = path.join(ROOT, 'public');
const CATALOG = path.join(ROOT, 'data', 'apps.json');
const DESKTOP_ICONS = path.join(ROOT, 'tools', 'DesktopIcons.exe');
const PORT = Number(process.env.PORT || 8765);
const HOST = '127.0.0.1';

const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.mp4': 'video/mp4',
  '.svg': 'image/svg+xml',
  '.ico': 'image/x-icon',
  '.woff2': 'font/woff2',
};

// 清单里的一个应用是否还真实存在。只查 .lnk 本身不够：软件删了/卸了以后快捷方式还在，
// 会变成点了没反应、也删不掉的死条目。所以 .lnk 还要看它真正指向的 exe 在不在。
function appIsAlive(a) {
  if (a.kind === 'url') return true;
  if (!a.cmd || !fs.existsSync(a.cmd)) return false;
  if (a.kind === 'lnk' && a.target && /^[A-Za-z]:[\\/]/.test(a.target) && !fs.existsSync(a.target)) {
    return false;
  }
  return true;
}

function readCatalog() {
  const raw = fs.readFileSync(CATALOG, 'utf8');
  const data = JSON.parse(raw);
  const live = data.apps.filter(appIsAlive);
  for (const a of live) {
    if (a.icon && !fs.existsSync(path.join(PUBLIC_DIR, a.icon))) a.icon = null;
  }
  const folders = (data.folders || []).filter(
    (f) => (f.path && fs.existsSync(f.path)) || (f.cmd && fs.existsSync(f.cmd))
  );
  for (const f of folders) {
    if (f.icon && !fs.existsSync(path.join(PUBLIC_DIR, f.icon))) f.icon = null;
  }
  return {
    generatedAt: data.generatedAt,
    categories: data.categories,
    apps: live,
    folders,
    missing: data.apps.length - live.length,
  };
}

function sendJson(res, code, obj) {
  const body = JSON.stringify(obj);
  res.writeHead(code, {
    'Content-Type': 'application/json; charset=utf-8',
    'Cache-Control': 'no-store',
    'Content-Length': Buffer.byteLength(body),
  });
  res.end(body);
}

// 桌面图标隐藏/恢复：同一个时间只允许一个请求，避免快速连点/并发搜索把开关反转。
function runDesktopIcons(action) {
  return new Promise((resolve, reject) => {
    execFile(
      DESKTOP_ICONS,
      [action],
      { windowsHide: true, timeout: 7000, encoding: 'utf8', maxBuffer: 64 * 1024 },
      (err, stdout, stderr) => {
        let data = null;
        try {
          data = JSON.parse(String(stdout || '').trim());
        } catch {
          /* 下面统一报错 */
        }
        if (err || !data || !data.ok) {
          const detail =
            (data && data.error) ||
            String(stderr || '').trim() ||
            (err && err.message) ||
            '桌面图标操作失败';
          reject(new Error(detail));
          return;
        }
        resolve(data);
      }
    );
  });
}

let desktopIconsQueue = Promise.resolve();
function requestDesktopIcons(action) {
  const job = desktopIconsQueue.then(() => runDesktopIcons(action));
  desktopIconsQueue = job.catch(() => {});
  return job;
}

// PowerShell 的 stderr 在 -EncodedCommand 下会变成 CLIXML，抽出可读的错误行
function cleanError(raw) {
  let s = String(raw || '').trim();
  if (!s) return '未知错误';
  if (s.includes('CLIXML')) {
    const lines = [...s.matchAll(/<S S="Error">([\s\S]*?)<\/S>/g)].map((m) => m[1]);
    s = lines.join('\n') || s;
    s = s.replace(/_x000D__x000A_/g, '\n').replace(/_x000D_/g, '').replace(/_x000A_/g, '\n');
    s = s.split('\n').map((l) => l.trim()).filter(Boolean).join(' ');
  }
  s = s.replace(/\s+/g, ' ').trim();
  return s.length > 200 ? s.slice(0, 200) + '…' : s;
}

// 启动后要把窗口提到前台的应用（按清单 id）。单实例应用（比如 DeepSeek Harness）
// 在已经开着时再点一次只是把新进程交给旧进程，旧窗口如果被最小化/被启动台挡在后面，
// 看起来就像"点了没反应"——这里补一次 还原 + 切前台。
const FOCUS_RULES = {
  dsh: { process: 'DeepSeek Harness' },
};

function focusAfterLaunch(app) {
  const rule = FOCUS_RULES[app.id];
  const script = path.join(ROOT, 'tools', 'focus-window.ps1');
  if (!rule || !fs.existsSync(script)) return;
  const args = ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', script];
  if (rule.process) args.push('-ProcessName', rule.process);
  if (rule.title) args.push('-Title', rule.title);
  args.push('-TimeoutMs', '15000');
  try {
    // 不用 detached：这台机器上 DETACHED_PROCESS + CREATE_NO_WINDOW 组合会让 powershell 子进程
    // 立刻退出（实测窗口永远提不上来）；普通 spawn + stdio ignore 足够，15 秒内自己结束。
    const child = spawn('powershell', args, { stdio: 'ignore', windowsHide: true });
    child.on('error', (e) => console.log(`[focus] spawn error: ${e.message}`));
    child.unref();
    console.log(`[focus] ${app.id} -> helper pid ${child.pid}`);
  } catch (e) {
    console.log(`[focus] throw: ${e.message}`);
  }
}

// 用 PowerShell 的 Start-Process 启动，等价于资源管理器里双击（文件夹交给资源管理器打开）
function launch(app) {
  const file = app.cmd || app.path;
  const quoted = (v) => String(v).replace(/'/g, "''");
  const args = app.args ? ` -ArgumentList '${quoted(app.args)}'` : '';
  // Start-Process 偶尔会对 .lnk 报「系统找不到指定的文件」（快捷方式被 shell 重写的瞬间），
  // 重试一次，再失败就交给 explorer.exe 打开，避免误报「打开失败」。
  const script = [
    '$e = @()',
    `try { Start-Process -FilePath '${quoted(file)}'${args}; exit 0 } catch { $e += $_.Exception.Message }`,
    `try { Start-Sleep -Milliseconds 400; Start-Process -FilePath '${quoted(file)}'${args}; exit 0 } catch { $e += $_.Exception.Message }`,
    `try { Start-Process -FilePath 'explorer.exe' -ArgumentList '"${quoted(file)}"'; exit 0 } catch { $e += $_.Exception.Message }`,
    `[Console]::Error.WriteLine(($e -join ' | ')); exit 1`,
  ].join('; ');
  const encoded = Buffer.from(script, 'utf16le').toString('base64');
  return new Promise((resolve) => {
    exec(
      `powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand ${encoded}`,
      { windowsHide: true, timeout: 15000 },
      (err, stdout, stderr) => {
        if (err) resolve({ ok: false, error: cleanError(stderr || err.message) });
        else resolve({ ok: true });
      }
    );
  });
}

function serveStatic(req, res) {
  let urlPath = decodeURIComponent(req.url.split('?')[0]);
  if (urlPath === '/') urlPath = '/index.html';
  const filePath = path.join(PUBLIC_DIR, path.normalize(urlPath).replace(/^(\.\.[/\\])+/, ''));
  if (!filePath.startsWith(PUBLIC_DIR)) {
    res.writeHead(403).end('forbidden');
    return;
  }
  fs.stat(filePath, (err, stat) => {
    if (err || !stat.isFile()) {
      res.writeHead(404, { 'Content-Type': 'text/plain; charset=utf-8' }).end('not found');
      return;
    }
    const ext = path.extname(filePath).toLowerCase();
    const headers = {
      'Content-Type': MIME[ext] || 'application/octet-stream',
      'Cache-Control': ['.html', '.js', '.css', '.json'].includes(ext)
        ? 'no-store'
        : 'public, max-age=86400',
      'Accept-Ranges': 'bytes',
    };

    // Chromium 播放 / 循环 <video> 时会发 Range 请求；不支持 206 的话 4K 背景会卡住或无法拖动。
    const range = req.headers.range;
    if (range) {
      const m = /^bytes=(\d*)-(\d*)$/.exec(range);
      let start = NaN;
      let end = NaN;
      if (m && (m[1] || m[2])) {
        if (m[1]) {
          start = Number(m[1]);
          end = m[2] ? Math.min(Number(m[2]), stat.size - 1) : stat.size - 1;
        } else {
          const suffix = Number(m[2]);
          start = Math.max(stat.size - suffix, 0);
          end = stat.size - 1;
        }
      }
      if (!Number.isSafeInteger(start) || !Number.isSafeInteger(end) || start < 0 || start > end || start >= stat.size) {
        res.writeHead(416, { 'Content-Range': `bytes */${stat.size}` }).end();
        return;
      }
      headers['Content-Range'] = `bytes ${start}-${end}/${stat.size}`;
      headers['Content-Length'] = end - start + 1;
      res.writeHead(206, headers);
      if (req.method === 'HEAD') return res.end();
      fs.createReadStream(filePath, { start, end }).pipe(res);
      return;
    }

    headers['Content-Length'] = stat.size;
    res.writeHead(200, headers);
    if (req.method === 'HEAD') return res.end();
    fs.createReadStream(filePath).pipe(res);
  });
}

const server = http.createServer((req, res) => {
  const url = req.url.split('?')[0];

  if (url === '/api/apps' && req.method === 'GET') {
    try {
      sendJson(res, 200, readCatalog());
    } catch (e) {
      sendJson(res, 500, { error: e.message });
    }
    return;
  }

  if (url === '/api/launch' && req.method === 'POST') {
    let body = '';
    req.on('data', (c) => {
      body += c;
      if (body.length > 4096) req.destroy();
    });
    req.on('end', async () => {
      let payload = {};
      try {
        payload = JSON.parse(body || '{}');
      } catch {
        return sendJson(res, 400, { ok: false, error: 'bad json' });
      }
      let catalog;
      try {
        catalog = readCatalog();
      } catch (e) {
        return sendJson(res, 500, { ok: false, error: e.message });
      }
      const app =
        catalog.apps.find((a) => a.id === payload.id) ||
        (catalog.folders || []).find((f) => f.id === payload.id);
      if (!app) return sendJson(res, 404, { ok: false, error: 'app not found' });
      const result = await launch(app);
      if (result.ok) focusAfterLaunch(app);
      console.log(`[launch] ${new Date().toLocaleTimeString()} ${app.name} -> ${result.ok ? 'ok' : result.error}`);
      sendJson(res, 200, { ok: result.ok, name: app.name, error: result.error || null });
    });
    return;
  }

  if (url === '/api/refresh' && req.method === 'POST') {
    const script = path.join(ROOT, 'tools', 'build-catalog.ps1');
    exec(
      `powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "${script}"`,
      { windowsHide: true, timeout: 180000 },
      (err, stdout, stderr) => {
        if (err) return sendJson(res, 500, { ok: false, error: (stderr || err.message).trim().slice(-400) });
        try {
          const d = readCatalog();
          sendJson(res, 200, { ok: true, count: d.apps.length, folders: (d.folders || []).length, generatedAt: d.generatedAt });
        } catch (e) {
          sendJson(res, 500, { ok: false, error: e.message });
        }
      }
    );
    return;
  }

  if (url === '/api/desktop-icons' && req.method === 'GET') {
    requestDesktopIcons('status')
      .then((data) => sendJson(res, 200, data))
      .catch((e) => sendJson(res, 500, { ok: false, error: e.message }));
    return;
  }

  if (url === '/api/desktop-icons' && req.method === 'POST') {
    let body = '';
    req.on('data', (c) => {
      body += c;
      if (body.length > 1024) req.destroy();
    });
    req.on('end', async () => {
      let payload;
      try {
        payload = JSON.parse(body || '{}');
      } catch {
        return sendJson(res, 400, { ok: false, error: '请求格式不正确' });
      }
      if (payload.action !== 'hide' && payload.action !== 'show') {
        return sendJson(res, 400, { ok: false, error: 'action 必须是 hide 或 show' });
      }
      try {
        const result = await requestDesktopIcons(payload.action);
        if (result.changed) {
          console.log(`[desktop-icons] ${new Date().toLocaleTimeString()} ${payload.action} -> hidden=${result.hidden}`);
        }
        sendJson(res, 200, result);
      } catch (e) {
        sendJson(res, 500, { ok: false, error: e.message });
      }
    });
    return;
  }

  if (url === '/api/ping') return sendJson(res, 200, { ok: true, pid: process.pid });
  serveStatic(req, res);
});

server.on('error', (e) => {
  console.error('[server]', e.code === 'EADDRINUSE' ? `端口 ${PORT} 已被占用` : e.message);
  process.exit(1);
});

server.listen(PORT, HOST, () => {
  console.log(`Launcher running: http://${HOST}:${PORT}`);
});
