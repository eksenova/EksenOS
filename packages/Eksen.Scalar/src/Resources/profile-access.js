(function () {
  if (window.__eksenScalarProfileAccessLoaded) return;
  window.__eksenScalarProfileAccessLoaded = true;

  const config = window.__eksenScalarProfileAccessConfig || {};
  const text = Object.assign({
    title: 'This documentation is protected',
    password: 'Password',
    submit: 'Open',
    invalid: 'The password is incorrect.',
    failed: 'Something went wrong. Try again.',
  }, config.text || {});

  const ACCESS_ENDPOINT = config.accessEndpoint;
  const HEADER = config.header || 'X-Api-Docs-Access';
  const DOCUMENT_PATH = (config.documentPath || '').toLowerCase();
  const STORAGE_KEY = config.storageKey || 'eksen.scalar.profile-access';
  const originalFetch = window.fetch.bind(window);

  function read() {
    try {
      const saved = JSON.parse(sessionStorage.getItem(STORAGE_KEY) || 'null');
      if (saved && saved.token && new Date(saved.expirationTime).getTime() > Date.now()) return saved.token;
    } catch (_) {}
    return null;
  }

  function clear() {
    try { sessionStorage.removeItem(STORAGE_KEY); } catch (_) {}
  }

  function isDocument(input) {
    try {
      const raw = typeof input === 'string' ? input : input instanceof URL ? input.toString() : input instanceof Request ? input.url : '';
      const url = new URL(raw, window.location.origin);
      return url.origin === window.location.origin && url.pathname.toLowerCase() === DOCUMENT_PATH;
    } catch (_) {
      return false;
    }
  }

  function lockedDocument() {
    return new Response(JSON.stringify({ openapi: '3.1.0', info: { title: text.title, version: '' }, paths: {} }), {
      status: 200,
      headers: { 'Content-Type': 'application/json' },
    });
  }

  window.fetch = async function (input, init) {
    if (!isDocument(input)) return originalFetch(input, init);
    const token = read();
    if (!token) {
      showWall();
      return lockedDocument();
    }
    const headers = new Headers((init && init.headers) || (input instanceof Request ? input.headers : undefined));
    headers.set(HEADER, token);
    const response = await originalFetch(input, Object.assign({}, init, { headers }));
    if (response.status === 401 || response.status === 403) {
      clear();
      showWall();
      return lockedDocument();
    }
    return response;
  };

  function escapeHtml(value) {
    return String(value).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  }

  function showWall(message) {
    let wall = document.getElementById('eks-profile-access');
    if (!wall) {
      wall = document.createElement('div');
      wall.id = 'eks-profile-access';
      wall.setAttribute('role', 'dialog');
      wall.setAttribute('aria-modal', 'true');
      wall.style.cssText = 'position:fixed;inset:0;z-index:2147483000;display:flex;align-items:center;justify-content:center;' +
        'background:var(--scalar-background-1,#fff);font-family:var(--scalar-font,system-ui,sans-serif);';
      const mount = () => document.body.appendChild(wall);
      if (document.body) mount(); else document.addEventListener('DOMContentLoaded', mount);
    }
    wall.innerHTML =
      '<form style="box-sizing:border-box;width:100%;max-width:340px;margin:16px;padding:24px;border:1px solid var(--scalar-border-color,#d9dce1);border-radius:4px">' +
      '<h1 style="margin:0 0 16px;font-size:18px;font-weight:600;color:var(--scalar-color-1,#1c1f24)">' + escapeHtml(text.title) + '</h1>' +
      '<label for="eks-profile-password" style="display:block;margin-bottom:6px;font-size:13px;font-weight:600;color:var(--scalar-color-1,#1c1f24)">' + escapeHtml(text.password) + '</label>' +
      '<input id="eks-profile-password" type="password" autocomplete="current-password" required style="box-sizing:border-box;width:100%;height:36px;padding:0 10px;border:1px solid var(--scalar-border-color,#b9bec7);border-radius:3px;font:inherit;background:transparent;color:var(--scalar-color-1,#1c1f24)">' +
      (message ? '<p role="alert" style="margin:10px 0 0;color:var(--scalar-color-red,#8a1f1f);font-size:14px">' + escapeHtml(message) + '</p>' : '') +
      '<button type="submit" style="box-sizing:border-box;width:100%;height:38px;margin-top:18px;border:0;border-radius:3px;background:var(--scalar-color-accent,#1f3f73);color:#fff;font:inherit;font-weight:600;cursor:pointer">' + escapeHtml(text.submit) + '</button>' +
      '</form>';
    const form = wall.querySelector('form');
    const input = wall.querySelector('input');
    setTimeout(() => input && input.focus(), 0);
    form.addEventListener('submit', async (event) => {
      event.preventDefault();
      try {
        const response = await originalFetch(ACCESS_ENDPOINT, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
          body: JSON.stringify({ password: input.value }),
        });
        if (!response.ok) {
          showWall(response.status === 401 || response.status === 403 ? text.invalid : text.failed);
          return;
        }
        const json = await response.json();
        sessionStorage.setItem(STORAGE_KEY, JSON.stringify({ token: json.accessToken, expirationTime: json.expirationTime }));
        window.location.reload();
      } catch (_) {
        showWall(text.failed);
      }
    });
  }

  if (!read()) showWall();
})();

export default {};
