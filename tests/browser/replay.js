(() => {
  'use strict';
  const view = document.getElementById('view');
  const revisions = JSON.parse(document.getElementById('revisions').textContent);
  let current = 1;
  let budget = 320;
  function showExcerpt() {
    const { source, packets } = revisions[current];
    const wire = packets[budget];
    const item = JSON.parse(wire).items[0];
    const matched = source.slice(item.start, item.end) === item.text;
    const mark = document.createElement('mark');
    mark.textContent = item.text;
    view.querySelector('.full').replaceChildren(source.slice(0, item.start), mark, source.slice(item.end));
    view.querySelector('.result p').textContent = item.text;
    view.querySelector('.tool').lastChild.textContent = ', maxBytes: ' + budget + ')';
    view.querySelector('.meta').textContent = (item.partial ? 'Excerpt' : 'Full note') +
      ' · UTF-16 range [' + item.start + ', ' + item.end + ')';
    view.querySelector('.verified').textContent = matched ? 'Quote verified' : 'Not current';
    view.querySelector('output').textContent = new TextEncoder().encode(wire).length + ' / ' + budget + ' bytes';
    view.querySelector('pre').textContent = wire;
  }
  function showNotice(index) {
    current = index;
    const expanded = [...view.querySelectorAll('details')].map(d => d.open);
    const template = document.getElementById(index === 1 ? 'correction' : 'original');
    view.replaceChildren(template.content.cloneNode(true));
    view.querySelectorAll('details').forEach((d, i) => { d.open = expanded[i] || false; });
    view.querySelector('#bytes').value = String(budget);
    showExcerpt();
  }
  view.addEventListener('click', event => {
    const button = event.target.closest('.versions button');
    if (!button) return;
    showNotice([...view.querySelectorAll('.versions button')].indexOf(button));
    view.querySelectorAll('.versions button')[current].focus({ preventScroll: true });
  });
  view.addEventListener('input', event => {
    if (event.target.id !== 'bytes') return;
    budget = Number(event.target.value);
    showExcerpt();
  });
  showNotice(1);
})();
