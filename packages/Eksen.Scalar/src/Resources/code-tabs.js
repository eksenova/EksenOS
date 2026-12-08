(function () {
  if (window.__eksenScalarCodeTabsLoaded) return;
  window.__eksenScalarCodeTabsLoaded = true;

  const CONTAINER_SELECTOR = '.eks-code-tabs';
  const STYLE_ID = 'eks-code-tabs-style';

  const LANGUAGE_LABELS = new Map([
    ['csharp', 'C#'],
    ['cs', 'C#'],
    ['js', 'Node.js'],
    ['javascript', 'Node.js'],
    ['ts', 'TypeScript'],
    ['typescript', 'TypeScript'],
    ['bash', 'Shell'],
    ['sh', 'Shell'],
    ['shell', 'Shell'],
    ['json', 'JSON'],
    ['http', 'HTTP'],
    ['python', 'Python'],
    ['php', 'PHP'],
    ['java', 'Java'],
    ['go', 'Go'],
  ]);

  const CSS = [
    '.eks-code-tabs { margin: 12px 0; }',
    '.eks-code-tabs > pre { display: none; margin-top: 0; }',
    '.eks-code-tabs > pre.eks-code-tabs-active { display: block; }',
    '.eks-code-tabs-strip { display: flex; flex-wrap: wrap; gap: 2px; margin-bottom: 8px;',
    '  border-bottom: 1px solid var(--scalar-border-color, rgba(128,128,128,.3)); }',
    '.eks-code-tabs-button { appearance: none; background: transparent; border: 0;',
    '  border-bottom: 2px solid transparent; margin-bottom: -1px; padding: 6px 12px; cursor: pointer;',
    '  font-family: var(--scalar-font); font-size: var(--scalar-mini, 12px); font-weight: 500;',
    '  color: var(--scalar-color-2, inherit); }',
    '.eks-code-tabs-button:hover { color: var(--scalar-color-1, inherit); }',
    '.eks-code-tabs-button-active { color: var(--scalar-color-1, inherit);',
    '  border-bottom-color: var(--scalar-color-accent, currentColor); }',
  ].join('\n');

  function injectStyle() {
    if (document.getElementById(STYLE_ID)) return;
    const style = document.createElement('style');
    style.id = STYLE_ID;
    style.textContent = CSS;
    document.head.appendChild(style);
  }

  function explicitLabelOf(pre) {
    const previous = pre.previousElementSibling;
    if (!previous || previous.tagName !== 'P') return null;

    const strong = previous.querySelector('strong');
    if (!strong || strong.textContent.trim() !== previous.textContent.trim()) return null;

    return { element: previous, text: strong.textContent.trim() };
  }

  function labelFor(pre, index) {
    const code = pre.querySelector('code');
    const classes = code ? Array.from(code.classList) : [];
    const languageClass = classes.find((name) => name.startsWith('language-'));
    if (!languageClass) return 'Örnek ' + (index + 1);
    const language = languageClass.slice('language-'.length).toLowerCase();
    return LANGUAGE_LABELS.get(language) || language;
  }

  function enhance(container) {
    if (container.dataset.eksCodeTabs === 'ready') return;

    const panels = Array.from(container.children).filter((child) => child.tagName === 'PRE');
    if (panels.length < 2) return;

    container.dataset.eksCodeTabs = 'ready';

    const strip = document.createElement('div');
    strip.className = 'eks-code-tabs-strip';
    strip.setAttribute('role', 'tablist');

    const buttons = panels.map((pre, index) => {
      const explicitLabel = explicitLabelOf(pre);
      if (explicitLabel) explicitLabel.element.remove();

      const button = document.createElement('button');
      button.type = 'button';
      button.className = 'eks-code-tabs-button';
      button.setAttribute('role', 'tab');
      button.textContent = explicitLabel ? explicitLabel.text : labelFor(pre, index);
      button.addEventListener('click', () => select(index));
      strip.appendChild(button);
      return button;
    });

    function select(selectedIndex) {
      panels.forEach((pre, index) => {
        pre.classList.toggle('eks-code-tabs-active', index === selectedIndex);
      });
      buttons.forEach((button, index) => {
        const isActive = index === selectedIndex;
        button.classList.toggle('eks-code-tabs-button-active', isActive);
        button.setAttribute('aria-selected', String(isActive));
      });
    }

    container.insertBefore(strip, container.firstChild);
    select(0);
  }

  function enhanceIn(root) {
    const scope = root && root.nodeType === 1 ? root : document.body;
    if (!scope) return;

    if (scope.matches && scope.matches(CONTAINER_SELECTOR)) enhance(scope);

    scope.querySelectorAll(CONTAINER_SELECTOR).forEach(enhance);
  }

  function start() {
    injectStyle();
    enhanceIn(document.body);

    let scheduled = false;
    const observer = new MutationObserver(() => {
      if (scheduled) return;
      scheduled = true;
      requestAnimationFrame(() => {
        scheduled = false;
        injectStyle();
        enhanceIn(document.body);
      });
    });

    observer.observe(document.documentElement, {
      childList: true,
      subtree: true,
    });
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', start);
  } else {
    start();
  }
})();

export default {};
