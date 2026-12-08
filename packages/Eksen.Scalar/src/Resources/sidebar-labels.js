(function () {
  if (window.__eksenScalarSidebarLabelsLoaded) return;
  window.__eksenScalarSidebarLabelsLoaded = true;

  const config = window.__eksenScalarSidebarLabelsConfig || {};
  const LABELS = new Map(Object.entries(config.labels || {}));
  if (LABELS.size === 0) return;

  function relabelIn(root) {
    const scope = root && root.nodeType === 1 ? root : document.body;
    if (!scope) return 0;

    const walker = document.createTreeWalker(scope, NodeFilter.SHOW_TEXT);
    const pending = [];

    while (walker.nextNode()) {
      const node = walker.currentNode;
      const raw = node.nodeValue;
      if (!raw) continue;
      const text = raw.trim();
      if (text && LABELS.has(text)) pending.push([node, text]);
    }

    for (const [node, text] of pending) {
      node.nodeValue = node.nodeValue.replace(text, LABELS.get(text));
    }

    return pending.length;
  }

  function start() {
    relabelIn(document.body);

    let scheduled = false;
    const observer = new MutationObserver(() => {
      if (scheduled) return;
      scheduled = true;
      requestAnimationFrame(() => {
        scheduled = false;
        relabelIn(document.body);
      });
    });

    observer.observe(document.documentElement, {
      childList: true,
      subtree: true,
      characterData: true,
    });
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', start);
  } else {
    start();
  }
})();

export default {};
