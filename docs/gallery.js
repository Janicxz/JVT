(() => {
  const shotDialog = document.querySelector('#jvt-shot-dialog');
  const shots = [...document.querySelectorAll('[data-jvt-shot]')];
  const restoreFocus = (dialog, opener) => {
    const current = document.activeElement;
    if (current === document.body || dialog.contains(current)) opener?.focus({preventScroll:true});
  };
  let shotIndex = 0;
  let shotOpener;
  if (shotDialog && typeof shotDialog.showModal === 'function' && shots.length) {
    const title = shotDialog.querySelector('[data-dialog-title]');
    const caption = shotDialog.querySelector('[data-dialog-caption]');
    const picture = shotDialog.querySelector('img');
    const count = shotDialog.querySelector('[data-dialog-count]');
    function renderShot(index) {
      shotIndex = (index + shots.length) % shots.length;
      const link = shots[shotIndex];
      title.textContent = link.dataset.title;
      caption.textContent = link.querySelector('[data-shot-caption]').textContent;
      picture.alt = link.querySelector('img').alt;
      picture.src = link.href;
      count.textContent = (shotIndex + 1) + ' / ' + shots.length;
    }
    shots.forEach((link, index) => link.addEventListener('click', event => {
      if (event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || shotDialog.open) return;
      event.preventDefault();
      shotOpener = link;
      link.focus({preventScroll:true});
      renderShot(index);
      shotDialog.showModal();
    }));
    shotDialog.querySelector('[data-shot-prev]').addEventListener('click', () => renderShot(shotIndex - 1));
    shotDialog.querySelector('[data-shot-next]').addEventListener('click', () => renderShot(shotIndex + 1));
    shotDialog.addEventListener('keydown', event => {
      if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return;
      event.preventDefault();
      renderShot(shotIndex + (event.key === 'ArrowLeft' ? -1 : 1));
    });
    shotDialog.addEventListener('close', () => restoreFocus(shotDialog, shotOpener));
  }

  const demo = document.querySelector('#demo-video');
  const demoDialog = document.querySelector('#jvt-demo-dialog');
  const launch = document.querySelector('[data-demo-expand]');
  if (!demo || !demoDialog || !launch || typeof demoDialog.showModal !== 'function') return;
  const enlarged = demoDialog.querySelector('video');
  const reduce = matchMedia('(prefers-reduced-motion: reduce)');
  let wasPlaying = false;
  let openedTime = 0;
  const seekWhenReady = (target, seconds) => {
    const apply = () => {
      if (Number.isFinite(target.duration)) target.currentTime = Math.min(seconds, Math.max(0, target.duration - .01));
    };
    if (target.readyState >= 1) apply();
    else target.addEventListener('loadedmetadata', apply, {once:true});
  };
  launch.hidden = false;
  launch.addEventListener('click', event => {
    if (demo.hidden) return;
    if (event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || demoDialog.open) return;
    event.preventDefault();
    launch.focus({preventScroll:true});
    wasPlaying = !demo.paused && !demo.ended;
    openedTime = demo.currentTime;
    demo.pause();
    const source = demo.currentSrc || demo.src || demo.querySelector('source')?.src;
    if (source && enlarged.src !== source) enlarged.src = source;
    enlarged.poster = demo.poster;
    demoDialog.showModal();
    seekWhenReady(enlarged, openedTime);
    if (wasPlaying && !reduce.matches) enlarged.play().catch(() => {});
  });
  demoDialog.addEventListener('close', () => {
    const position = enlarged.currentTime || openedTime;
    enlarged.pause();
    seekWhenReady(demo, position);
    if (wasPlaying && !reduce.matches) demo.play().catch(() => {});
    restoreFocus(demoDialog, launch);
  });
})();
