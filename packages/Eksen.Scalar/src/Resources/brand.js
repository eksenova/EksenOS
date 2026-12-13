(function () {
  if (window.__eksenScalarBrandLoaded) return;
  window.__eksenScalarBrandLoaded = true;

  const config = (window.__eksenScalarBrandConfig && typeof window.__eksenScalarBrandConfig === 'object')
    ? window.__eksenScalarBrandConfig
    : {};
  const KEY = config.key || null;
  const HEADER = config.headerName || 'X-Brand';
  const PREFIXES = Array.isArray(config.apiPathPrefixes) && config.apiPathPrefixes.length > 0
    ? config.apiPathPrefixes.map(function (p) { return String(p).toLowerCase(); })
    : ['/api/'];
  let apiBase = null;
  try {
    apiBase = config.apiBaseUrl ? new URL(config.apiBaseUrl) : null;
  } catch (_) {
    apiBase = null;
  }

  window.__eksenScalarBrand = { key: KEY, apiBaseUrl: apiBase ? apiBase.origin : null };

  function plan(rawUrl) {
    let url;
    try {
      url = new URL(rawUrl, window.location.href);
    } catch (_) {
      return null;
    }
    const path = url.pathname.toLowerCase();
    if (!PREFIXES.some(function (prefix) { return path.startsWith(prefix); })) return null;
    const own = url.origin === window.location.origin;
    const brandApi = apiBase !== null && url.origin === apiBase.origin;
    if (!own && !brandApi) return null;
    if (own && apiBase !== null && apiBase.origin !== window.location.origin) {
      url = new URL(url.pathname + url.search + url.hash, apiBase.origin);
    }
    return url.toString();
  }

  const originalFetch = window.fetch.bind(window);

  window.fetch = function brandFetch(input, init) {
    const rawUrl = input instanceof Request ? input.url : String(input);
    const target = plan(rawUrl);
    if (target === null) return originalFetch(input, init);
    const headers = new Headers((init && init.headers) || (input instanceof Request ? input.headers : undefined));
    if (KEY) headers.set(HEADER, KEY);
    if (input instanceof Request) {
      return originalFetch(new Request(target, input), Object.assign({}, init || {}, { headers: headers }));
    }
    return originalFetch(target, Object.assign({}, init || {}, { headers: headers }));
  };

  const OriginalXhr = window.XMLHttpRequest;
  if (OriginalXhr) {
    const proto = OriginalXhr.prototype;
    const origOpen = proto.open;
    const origSend = proto.send;

    proto.open = function (method, url) {
      const target = plan(url);
      this.__eksBrand = target !== null;
      if (target !== null) {
        const args = Array.prototype.slice.call(arguments);
        args[1] = target;
        return origOpen.apply(this, args);
      }
      return origOpen.apply(this, arguments);
    };

    proto.send = function () {
      if (this.__eksBrand && KEY) {
        try {
          this.setRequestHeader(HEADER, KEY);
        } catch (_) {
        }
      }
      return origSend.apply(this, arguments);
    };
  }
})();

export default {};
