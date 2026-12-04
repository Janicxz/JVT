(() => {
  const button = document.querySelector('#demo-toggle');
  const media = document.querySelector('#demo-image');
  const label = document.querySelector('#demo-label');
  const icon = button.querySelector('.play-icon');
  const status = document.querySelector('#demo-status');
  let playing = false;
  function setPlaying(next) {
    playing = next;
    media.src = next ? media.dataset.animation : media.dataset.poster;
    label.textContent = next ? 'Stop demo' : 'Play demo';
    icon.textContent = next ? '■' : '▶';
    status.textContent = next ? 'Playing the looping clip demo.' : 'Demo stopped.';
  }
  media.addEventListener('error', () => {
    if (playing) {
      setPlaying(false);
      status.textContent = 'The demo could not load. Try again.';
    }
  });
  button.addEventListener('click', () => setPlaying(!playing));
  button.hidden = false;
})();
