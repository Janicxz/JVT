(() => {
  const button = document.querySelector('#demo-toggle');
  const media = document.querySelector('#demo-image');
  const source = document.querySelector('#demo-source');
  const label = document.querySelector('#demo-label');
  const icon = button.querySelector('.play-icon');
  const status = document.querySelector('#demo-status');
  const motion = matchMedia('(prefers-reduced-motion: reduce)');
  let playing = !motion.matches;
  function showState() {
    label.textContent = playing ? 'Stop demo' : 'Play demo';
    icon.textContent = playing ? '■' : '▶︎';
  }
  function setPlaying(next, announce = false) {
    playing = next;
    source.media = next ? 'all' : 'not all';
    showState();
    if (announce) status.textContent = next ? 'Playing the looping clip demo.' : 'Demo stopped.';
  }
  function recover() {
    if (!playing) return;
    setPlaying(false);
    status.textContent = 'The demo could not load. Try again.';
  }
  media.addEventListener('error', recover);
  button.addEventListener('click', () => setPlaying(!playing, true));
  motion.addEventListener('change', () => setPlaying(!motion.matches));
  showState();
  if (playing && media.complete && media.currentSrc.endsWith('/demo.gif') && !media.naturalWidth) recover();
  button.hidden = false;

  const links = Array.from(document.querySelectorAll('.sitebar nav a[href^="#"]'));
  const sections = links.map(link => document.getElementById(link.hash.slice(1)));
  const scene = document.querySelector('.scroll-scene');
  const progress = document.querySelector('#scroll-progress');
  const toTop = document.querySelector('#to-top');
  const header = document.querySelector('.sitebar');
  let active = -1;
  let queued = false;
  function draw() {
    queued = false;
    const distance = document.documentElement.scrollHeight - innerHeight;
    const amount = distance > 0 ? Math.max(0, Math.min(1, scrollY / distance)) : 0;
    const marker = Math.max(header.offsetHeight + 20, innerHeight * 0.3);
    let next = 0;
    for (let i = 1; i < sections.length; i++) {
      if (sections[i].getBoundingClientRect().top <= marker) next = i;
    }
    if (amount >= 0.995) next = sections.length - 1;
    if (next !== active) {
      if (active >= 0) links[active].removeAttribute('aria-current');
      links[next].setAttribute('aria-current', 'location');
      scene.dataset.chapter = sections[next].id;
      active = next;
    }
    progress.style.transform = 'scaleX(' + amount + ')';
    if (!motion.matches) scene.style.setProperty('--drift', (-64 * amount) + 'px');
    toTop.hidden = scrollY < 220;
  }
  function requestDraw() {
    if (queued) return;
    queued = true;
    requestAnimationFrame(draw);
  }
  toTop.addEventListener('click', () => sections[0].focus({preventScroll:true}));
  addEventListener('scroll', requestDraw, {passive:true});
  addEventListener('resize', requestDraw, {passive:true});
  addEventListener('pageshow', requestDraw);
  motion.addEventListener('change', requestDraw);
  draw();
})();
