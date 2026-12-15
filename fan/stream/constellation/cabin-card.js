// MSFS page: Cabin Companion card (desktop side). Reads /constellation/cabin.json every 3 s.
(() => {
  const box = document.getElementById('cabBody'), info = document.getElementById('cabInfo');
  if (!box) return;
  const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const POST = (u) => fetch(u, { method: 'POST', headers: { 'X-MooseNet': 'desk' } }).then((r) => r.json());
  const until = (t) => { const s = Math.max(0, Math.round((new Date(t) - Date.now()) / 1000)); return s >= 60 ? Math.round(s / 60) + ' min' : s + ' s'; };
  let code = null, latest = null;
  const tile = (label, value) => value == null ? '' : '<div title="' + esc(label + ': ' + value) + '"><span>' + esc(label) + '</span><b>' + esc(value) + '</b></div>';
  function titles() { box.querySelectorAll('.cab-note, .cab-row, .cab-code, .cab-section, input').forEach(e => e.title = e.textContent.trim() || e.placeholder || 'Pairing code'); info.title = info.textContent; }
  function paint(c) {
    latest = c;
    if (!c.paired) {
      info.textContent = c.on ? 'not paired' : 'off';
      if (document.getElementById('cabCode')) { titles(); return; }
      box.innerHTML = `<div class="cab-row" title="Pair this PC with the cabin backend (one-time code from the backend's pairing-bootstrap.code)">PAIR DESKTOP <input id="cabCode" inputmode="numeric" maxlength="6" placeholder="code"><button class="btn" id="cabPair">PAIR</button></div>${c.error ? `<div class="cab-note">${esc(c.error)}</div>` : ''}`;
      document.getElementById('cabPair').onclick = async () => { const r = await POST('/constellation/cabin/pair?code=' + encodeURIComponent(document.getElementById('cabCode').value)); if (!r.ok) alertBox(r.error); };
      titles(); return;
    }
    const f = c.flight, a = c.airline || {};
    info.textContent = (c.note || '') + (c.crew_online && c.crew_online.length ? ' · crew: ' + c.crew_online.join(', ') : ' · no crew online');
    const open = f && !f.closed ? (f.events || []).filter((e) => e.state === 'open' || e.state === 'active') : [];
    const next = open[0];
    const sat = f ? Math.round((f.satisfaction || 0) * 100) : null;
    box.innerHTML = `
      <div class="cab-brand" title="Mach &amp; Moose Skyways"><img src="brand/silver-moose.png" alt="Mach &amp; Moose Skyways silver tail emblem"><div><b>Mach &amp; Moose Skyways</b><span>PASSENGER OPERATIONS</span></div></div>
      <div class="cab-grid">
        ${f && !f.closed ? tile('FLIGHT', [f.flight_no, f.dep, f.arr].filter(Boolean).join(' · ')) + tile('BOARDED', f.pax) + tile('HAPPINESS', f.satisfaction == null ? null : sat + '%') : ''}
        ${next ? tile('NEXT EVENT', next.title + ' · ' + until(next.deadline)) : ''}
        ${c.airline ? tile((c.airline.name === 'Mach Moose Skyways' ? 'Mach & Moose Skyways' : c.airline.name) || 'AIRLINE', [a.level != null ? 'Lv ' + a.level : '', a.cash != null ? a.cash.toLocaleString() + ' cr' : '', a.reputation != null ? 'rep ' + Math.round(a.reputation) : ''].filter(Boolean).join(' · ')) : ''}
        ${a.plan ? tile('NEXT PLAN', a.plan.from + '–' + a.plan.to) : ''}
      </div>
      ${f && !f.closed && f.phase ? '<div class="cab-status" title="Flight phase: ' + esc(f.phase) + '"><span>PHASE</span><b>' + esc(f.phase).toUpperCase() + '</b>' + (f.aircraft ? '<span title="' + esc(f.aircraft) + '">' + esc(f.aircraft) + '</span>' : '') + '</div>' : ''}
      ${f && f.events && f.events.length ? '<div class="cab-section">CABIN ACTIVITY</div><div class="cab-ledger">' + f.events.slice().reverse().slice(0, 6).map(e => '<div title="' + esc([e.title, e.body, e.state, e.by].filter(Boolean).join(' · ')) + '"><b>' + esc(e.title) + '</b><span>' + esc(e.by || e.state) + '</span><strong>' + (e.score != null ? Math.round(e.score * 100) + '%' : e.deadline ? until(e.deadline) : '') + '</strong></div>').join('') + '</div>' : ''}
      ${a.cabin ? '<div class="cab-section">CABIN EQUIPMENT</div><div class="cab-equipment">' + Object.entries(a.cabin).map(([k,v]) => tile(k.toUpperCase(), 'Lv ' + v)).join('') + '</div>' : ''}
      ${a.kitchen && a.kitchen.stock != null ? '<div class="cab-note" title="Catering inventory: ' + esc(a.kitchen.stock) + ' meal packs">CATERING · ' + esc(a.kitchen.stock) + ' meal packs ready</div>' : ''}
      ${f && f.closed && f.result ? `<div class="cab-note" title="Last flight result">LAST: ${'★'.repeat(f.result.stars)}${'☆'.repeat(5 - f.result.stars)} · ${Math.round(f.result.satisfaction * 100)}% · ${esc(f.result.landing_word)} landing · profit ${f.result.profit.toLocaleString()}</div>` : ''}
      <div class="cab-row"><button class="btn" id="cabCrew" title="Make a one-time code to add a crew member's phone">ADD A CREW MEMBER</button>${code ? `<b class="cab-code" title="Valid for 15 minutes">${esc(code)}</b>` : ''}
        ${c.url ? `<a class="btn ghost" href="${esc(c.url)}/cabin/" target="_blank" rel="noopener" title="Open the Cabin web app">OPEN CABIN ▸</a>` : ''}</div>
      ${c.error ? `<div class="cab-note warn">${esc(c.error)}</div>` : ''}`;
    document.getElementById('cabCrew').onclick = async () => { const r = await POST('/constellation/cabin/crewcode'); code = r.code || null; if (!r.code) alertBox(r.detail || r.error || 'no code'); paint(latest); };
    titles();
  }
  function alertBox(m) { const n = document.createElement('div'); n.className = 'cab-note warn'; n.textContent = m; n.title = m; box.append(n); }
  async function poll() { try { paint(await (await fetch('/constellation/cabin.json', { cache: 'no-store' })).json()); } catch (e) { info.textContent = 'desk offline'; info.title = 'Desktop bridge is offline'; box.replaceChildren(); } }
  poll(); ApertureIdle.poll(poll,3000);
})();
