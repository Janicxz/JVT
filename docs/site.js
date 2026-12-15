(() => {
  const languages = new Map(Array.from(document.querySelectorAll('.language-selector [data-language]'),
    (link) => [link.dataset.language, link]));
  try {
    const chosen = languages.get(localStorage.getItem('jvt-language'));
    if (chosen && chosen.pathname !== '/JVT/' && location.pathname === '/JVT/' && !location.hash && !location.search) {
      location.replace(chosen.pathname);
      return;
    }
  } catch {}
  for (const [locale, link] of languages) {
    link.addEventListener('click', () => {
      try { localStorage.setItem('jvt-language', locale); } catch {}
      const section = location.hash.slice(1);
      link.hash = /^(main|overview|features|gallery|discord|setup|faq|download)$/.test(section) ? section : '';
    });
  }

  const motion = matchMedia('(prefers-reduced-motion: reduce)');
  const video = document.querySelector('#demo-video');
  const poster = document.querySelector('#demo-poster-fallback');
  const fallback = document.querySelector('#demo-fallback');
  video.addEventListener('error', () => {
    video.hidden = true;
    poster.hidden = false;
    fallback.hidden = false;
    document.querySelector('#expand-demo').href = '/JVT/demo.gif';
  });
  video.muted = true;
  if (!motion.matches) void video.play().catch(() => {});
  motion.addEventListener('change', () => {
    if (motion.matches) video.pause();
  });

  const nav = document.querySelector('.chapter-nav');
  const entries = Array.from(nav.querySelectorAll('a[href^="#"]')).map(link => ({
    link, section: document.getElementById(link.hash.slice(1))
  })).filter(item => item.section);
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
    for (let i = 1; i < entries.length; i++) {
      if (entries[i].section.getBoundingClientRect().top <= marker) next = i;
    }
    if (distance > 4 && amount >= 0.995) next = entries.length - 1;
    if (next !== active) {
      if (active >= 0) entries[active].link.removeAttribute('aria-current');
      const {link, section} = entries[next];
      link.setAttribute('aria-current', 'location');
      scene.dataset.chapter = section.id;
      const linkBounds = link.getBoundingClientRect();
      const navBounds = nav.getBoundingClientRect();
      if (linkBounds.left < navBounds.left || linkBounds.right > navBounds.right) {
        nav.scrollLeft += linkBounds.left + linkBounds.width / 2 - navBounds.left - navBounds.width / 2;
      }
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
  toTop.addEventListener('click', (event) => {
    event.preventDefault();
    history.replaceState(null, '', location.pathname + location.search);
    entries[0].section.focus({preventScroll:true});
    scrollTo({top:0, behavior:motion.matches ? 'instant' : 'smooth'});
  });
  addEventListener('scroll', requestDraw, {passive:true});
  addEventListener('resize', requestDraw, {passive:true});
  addEventListener('pageshow', requestDraw);
  motion.addEventListener('change', requestDraw);
  draw();
})();
