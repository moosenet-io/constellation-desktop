// MooseNet overlay helper (placeholder set; Codex stream-overlays-1207 replaces the pages). Polls /live.json each second.
const Q = new URLSearchParams(location.search), THEME = Q.get('theme') || document.body.dataset.theme || 'moosenet';
const THEMES = { moosenet: ['#934BFF', '#2BE7DF', '#F06ACF'], msfs: ['#2BE7A0', '#2BB7E7', '#E7D22B'], factorio: ['#F5A028', '#C8462B', '#E7D7A0'], rimworld: ['#C8BE78', '#799143', '#E5D588'], battlefield: ['#E0892B', '#8A9A5B', '#EDE6CC'] };
function setPal(p) { const r = document.documentElement.style; ['--c1', '--c2', '--c3'].forEach((k, i) => r.setProperty(k, p[i])); }
setPal(THEMES[THEME] || THEMES.moosenet);
const fmt = ms => { const s = Math.max(0, Math.floor(ms / 1000)); return Math.floor(s / 60) + ':' + String(s % 60).padStart(2, '0'); };
const up = s => { const h = Math.floor(s / 3600), m = Math.floor(s / 60) % 60, x = s % 60; return (h ? h + ':' + String(m).padStart(2, '0') : m) + ':' + String(x).padStart(2, '0'); };
async function tick() {
  try {
    const d = await (await fetch('/live.json', { cache: 'no-store' })).json(); if (Q.get('follow') !== '0') setPal(d.palette);
    document.querySelectorAll('[data-k]').forEach(e => { const k = e.dataset.k; let v = '';
      if (k === 'clock') v = d.clock; else if (k === 'track') v = d.music.track || ''; else if (k === 'artist') v = d.music.artist || ''; else if (k === 'uptime') v = d.session.live ? up(d.session.uptime_s) : 'offline';
      else if (k === 'scene') v = d.session.scene || ''; else if (k === 'water') v = d.pc.water_c.toFixed(1) + '°'; else if (k === 'cpu') v = Math.round(d.pc.cpu_c) + '°'; else if (k === 'gpu') v = Math.round(d.pc.gpu_c) + '°'; else if (k === 'watts') v = Math.round(d.pc.load_w) + ' W';
      else if (k === 'time') v = fmt(d.music.progress_ms) + ' / ' + fmt(d.music.duration_ms); e.textContent = v; });
    document.querySelectorAll('[data-art]').forEach(e => { if (d.music.art && e.src !== d.music.art) e.src = d.music.art; e.style.opacity = d.music.track ? 1 : 0; });
    document.querySelectorAll('[data-prog]').forEach(e => e.style.width = (d.music.duration_ms ? 100 * d.music.progress_ms / d.music.duration_ms : 0) + '%');
    document.querySelectorAll('[data-live]').forEach(e => e.classList.toggle('on', !!d.session.live));
    document.querySelectorAll('[data-music]').forEach(e => e.style.opacity = d.music.track ? 1 : 0);
  } catch (e) { }
}
tick(); setInterval(tick, 1000);
const cd = document.querySelector('[data-countdown]'); if (cd) { let end = Date.now() + (parseFloat(Q.get('min') || '5') * 60000); setInterval(() => { const s = Math.max(0, Math.round((end - Date.now()) / 1000)); cd.textContent = s ? Math.floor(s / 60) + ':' + String(s % 60).padStart(2, '0') : 'any second now'; }, 250); }
document.querySelectorAll('[data-handle]').forEach(e => e.textContent = Q.get('handle') || 'twitch.tv/moose');
