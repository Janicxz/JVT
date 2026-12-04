(() => {
  'use strict';
  const fi = document.documentElement.lang.toLowerCase().startsWith('fi');
  const locale = fi ? 'fi-FI' : 'en-US';
  const integers = new Intl.NumberFormat(locale);
  const decimal = new Intl.NumberFormat(locale, { maximumFractionDigits: 1 });
  const units = 1024 * 1024;
  const repo = 'https://github.com/Janicxz/JVT';
  // Match ExportPresets.Defaults and the one-audio-track path in VerifiedExport.cs (JVT v2.1.0).
  const presets = {
    free: { mib: 19, requestedVideo: 4500 },
    basic: { mib: 47, requestedVideo: 8500 },
    nitro: { mib: 953, requestedVideo: 16000 }
  };

  function initCalculator(section) {
    const fieldset = section.querySelector('#budget-fields');
    const plan = section.querySelector('#budget-plan');
    const duration = section.querySelector('#budget-duration');
    const custom = section.querySelector('#budget-custom');
    const output = section.querySelector('#budget-result');
    const breakdown = section.querySelector('#budget-breakdown');
    const target = section.querySelector('#budget-target');
    const kbps = (rate) => integers.format(rate) + ' kb/s';
    function update() {
      const preset = presets[plan.value];
      const invalid = [duration, custom].find((item) => !item.validity.valid);
      for (const item of [duration, custom]) {
        if (item.validity.valid) item.removeAttribute('aria-invalid');
        else item.setAttribute('aria-invalid', 'true');
      }
      if (!preset || invalid) {
        output.value = '—';
        breakdown.textContent = invalid === custom
          ? (fi ? 'Anna kokonaislukuna 1–102 400 MiB tai jätä tyhjäksi.' : 'Enter a whole number from 1 to 102,400 MiB, or leave it blank.')
          : (fi ? 'Anna pituudeksi 0,1–86 400 sekuntia.' : 'Enter a duration from 0.1 to 86,400 seconds.');
        target.textContent = '';
        return;
      }

      const mib = custom.value === '' ? preset.mib : custom.valueAsNumber;
      const total = mib * units * 8 * 0.94 / (1000 * duration.valueAsNumber);
      const audio = Math.trunc(Math.max(32, Math.min(128, total / 3)));
      const headroom = Math.floor(total - audio);
      breakdown.textContent = fi
        ? 'Kokoraja ' + decimal.format(mib) + ' MiB · ääni ' + kbps(audio) + ' · varaus 6 %'
        : decimal.format(mib) + ' MiB cap · ' + kbps(audio) + ' audio · 6% reserved';
      if (headroom < 32) {
        output.value = '—';
        target.textContent = fi
          ? 'Tällä rajalla videolle ei jää käytännössä tilaa. Lyhennä klippiä tai nosta kokorajaa.'
          : 'No practical video budget. Shorten the clip or raise the cap.';
        return;
      }
      output.value = kbps(headroom);
      const initial = kbps(Math.min(headroom, preset.requestedVideo));
      target.textContent = fi ? 'JVT:n lähtötavoite tällä esiasetuksella: ' + initial + '.'
        : 'Initial JVT video target for this preset: ' + initial + '.';
    }
    fieldset.disabled = false;
    section.addEventListener('input', update);
    section.addEventListener('change', update);
    update();
  }

  async function initRelease(card) {
    const controller = new AbortController();
    const timeout = setTimeout(() => controller.abort(), 5500);
    try {
      const response = await fetch('https://api.github.com/repos/Janicxz/JVT/releases/latest', {
        headers: { Accept: 'application/vnd.github+json' },
        signal: controller.signal,
        mode: 'cors',
        credentials: 'omit'
      });
      if (!response.ok) return;
      const release = await response.json();
      const zipName = 'JVT-Windows-Portable.zip';
      const hashesName = 'SHA256SUMS.txt';
      if (release.draft !== false || release.prerelease !== false || typeof release.tag_name !== 'string'
          || !/^v?[0-9]+\.[0-9]+\.[0-9]+$/.test(release.tag_name) || !Array.isArray(release.assets)) return;
      const zip = release.assets.find((asset) => asset && asset.name === zipName);
      if (!zip || !Number.isSafeInteger(zip.size) || zip.size < 1) return;
      const date = new Date(release.published_at);
      if (typeof release.published_at !== 'string' || Number.isNaN(date.valueOf())) return;
      const hashes = release.assets.some((asset) => asset && asset.name === hashesName);
      const installerName = 'JVT-Windows-Setup.exe';
      const install = release.assets.find((asset) => asset && asset.name === installerName
        && Number.isSafeInteger(asset.size) && asset.size > 0);
      const installDigest = typeof install?.digest === 'string' && /^sha256:([a-f0-9]{64})$/i.exec(install.digest);
      const match = typeof zip.digest === 'string' && /^sha256:([a-f0-9]{64})$/i.exec(zip.digest);
      const tag = encodeURIComponent(release.tag_name);
      const assetRoot = repo + '/releases/download/' + tag + '/';
      const time = card.querySelector('[data-release-date]');
      card.querySelector('[data-release-version]').textContent = release.tag_name;
      time.dateTime = date.toISOString().slice(0, 10);
      time.textContent = new Intl.DateTimeFormat(locale, {
        day: 'numeric', month: fi ? 'numeric' : 'short', year: 'numeric', timeZone: 'UTC'
      }).format(date);
      card.querySelector('[data-release-size]').textContent = decimal.format(zip.size / units) + ' MiB';
      card.querySelector('[data-release-zip]').href = assetRoot + zipName;
      card.querySelector('[data-release-notes]').href = repo + '/releases/tag/' + tag;
      const checksumLink = card.querySelector('[data-release-checksum]');
      checksumLink.href = hashes ? assetRoot + hashesName : repo + '/releases/tag/' + tag;
      checksumLink.closest('p').hidden = !hashes;
      const digest = card.querySelector('[data-release-digest]');
      digest.textContent = match ? match[1].toLowerCase() : '';
      digest.hidden = !match;
      card.querySelector('[data-zip-label]').hidden = !match;
      if (install) {
        const link = card.querySelector('[data-release-installer]');
        link.href = assetRoot + installerName;
        link.querySelector('[data-release-installer-size]').textContent = '(' + decimal.format(install.size / units) + ' MiB)';
        link.hidden = false;
        card.querySelector('[data-release-installer-note]').hidden = false;
      }
      if (installDigest) {
        card.querySelector('[data-release-installer-digest]').textContent = installDigest[1].toLowerCase();
        card.querySelector('[data-installer-digest-row]').hidden = false;
      }
      card.querySelector('.release-verify').hidden = !hashes && !match && !installDigest;
      card.querySelector('[data-release-fallback]').hidden = true;
    } catch {
      // Rate limits, offline users and transient API failures retain the verified static download.
    } finally {
      clearTimeout(timeout);
    }
  }

  const calculator = document.querySelector('[data-budget-tool]');
  if (calculator) initCalculator(calculator);
  const release = document.querySelector('[data-release-card]');
  if (release) initRelease(release);
})();
