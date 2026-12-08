/* Glass calendar for every date and date-time field. The real <input> stays in place, so
   form posting, server binding and validation keep working exactly as before. */
(function () {
  'use strict';
  var MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
  var DOW = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
  var ICON = '<svg class="ic" viewBox="0 0 24 24" aria-hidden="true"><rect x="3" y="4" width="18" height="18" rx="3"/><line x1="16" y1="2" x2="16" y2="6"/><line x1="8" y1="2" x2="8" y2="6"/><line x1="3" y1="10" x2="21" y2="10"/></svg>';
  var reduce = window.matchMedia && matchMedia('(prefers-reduced-motion: reduce)').matches;
  var pop = null, scrim = null, owner = null, st = null;

  function pad(n) { return String(n).padStart(2, '0'); }
  function iso(d) { return d.getFullYear() + '-' + pad(d.getMonth() + 1) + '-' + pad(d.getDate()); }
  function parse(v) {
    var m = /^(\d{4})-(\d{2})-(\d{2})(?:T(\d{2}):(\d{2}))?/.exec(v || '');
    return m ? new Date(+m[1], +m[2] - 1, +m[3], +(m[4] || 0), +(m[5] || 0)) : null;
  }
  function day(d) { return new Date(d.getFullYear(), d.getMonth(), d.getDate()); }
  function same(a, b) { return !!a && !!b && iso(a) === iso(b); }
  function fire(el) { el.dispatchEvent(new Event('input', { bubbles: true })); el.dispatchEvent(new Event('change', { bubbles: true })); }

  function enhance(input) {
    if (input.dataset.dp) return;
    input.dataset.dp = '1';
    var wrap = document.createElement('span');
    wrap.className = 'dp';
    input.parentNode.insertBefore(wrap, input);
    wrap.appendChild(input);
    var btn = document.createElement('button');
    btn.type = 'button'; btn.className = 'dp-btn'; btn.setAttribute('aria-label', 'Open calendar'); btn.innerHTML = ICON;
    wrap.appendChild(btn);
    btn.addEventListener('click', function (e) { e.preventDefault(); if (owner === input) close(true); else openPicker(input); });
    input.addEventListener('keydown', function (e) { if ((e.altKey && e.key === 'ArrowDown') || e.key === 'F4') { e.preventDefault(); openPicker(input); } });
  }

  function openPicker(input) {
    if (pop) close(false);
    owner = input;
    var withTime = input.type === 'datetime-local';
    var sel = parse(input.value), base = sel || new Date();
    st = {
      withTime: withTime, sel: sel ? day(sel) : null, mode: 'days', refocus: true,
      view: new Date(base.getFullYear(), base.getMonth(), 1), focus: day(base),
      h: sel ? sel.getHours() : base.getHours(), m: sel ? sel.getMinutes() : base.getMinutes(),
      min: input.min ? parse(input.min) : null, max: input.max ? parse(input.max) : null,
      canClear: !input.hasAttribute('data-val-required') && !input.required
    };
    pop = document.createElement('div');
    pop.className = 'dp-pop';
    pop.setAttribute('role', 'dialog');
    pop.setAttribute('aria-label', withTime ? 'Choose date and time' : 'Choose date');
    document.body.appendChild(pop);
    if (innerWidth < 640) {
      pop.classList.add('sheet');
      scrim = document.createElement('div'); scrim.className = 'dp-scrim';
      scrim.addEventListener('click', function () { close(true); });
      document.body.appendChild(scrim);
    }
    pop.addEventListener('click', onClick);
    pop.addEventListener('change', onChange);
    pop.addEventListener('keydown', onKey);
    render();
  }

  function close(focus) {
    if (!pop) return;
    var p = pop, s = scrim, o = owner;
    pop = null; scrim = null; owner = null; st = null;
    p.classList.add('closing');
    if (s) s.remove();
    setTimeout(function () { p.remove(); }, reduce ? 0 : 150);
    if (focus && o) o.focus();
  }

  function place() {
    if (!pop || pop.classList.contains('sheet')) return;
    var r = owner.getBoundingClientRect(), w = pop.offsetWidth, h = pop.offsetHeight;
    var left = Math.max(8, Math.min(innerWidth - w - 8, r.left)), top = r.bottom + 8, up = false;
    if (top + h > innerHeight - 8 && r.top - h - 8 > 8) { top = r.top - h - 8; up = true; }
    pop.style.left = left + 'px'; pop.style.top = Math.max(8, top) + 'px';
    pop.style.transformOrigin = up ? '50% 100%' : '50% 0';
  }

  function disabled(d) { return (st.min && d < day(st.min)) || (st.max && d > day(st.max)); }

  function render() {
    var y = st.view.getFullYear(), mo = st.view.getMonth(), h = '';
    if (st.mode === 'months') {
      h += '<div class="dp-head"><button type="button" class="dp-nav" data-a="prev-year" aria-label="Previous year">&lsaquo;</button>' +
           '<button type="button" class="dp-title" data-a="to-days">' + y + '</button>' +
           '<button type="button" class="dp-nav" data-a="next-year" aria-label="Next year">&rsaquo;</button></div><div class="dp-months">';
      for (var i = 0; i < 12; i++) h += '<button type="button" data-a="month" data-m="' + i + '" class="' + (i === mo ? 'on' : '') + '">' + MONTHS[i].slice(0, 3) + '</button>';
      h += '</div>';
    } else {
      h += '<div class="dp-head"><button type="button" class="dp-nav" data-a="prev" aria-label="Previous month">&lsaquo;</button>' +
           '<button type="button" class="dp-title" data-a="to-months" aria-label="Choose month and year">' + MONTHS[mo] + ' ' + y + '</button>' +
           '<button type="button" class="dp-nav" data-a="next" aria-label="Next month">&rsaquo;</button></div>';
      h += '<div class="dp-dow">' + DOW.map(function (d) { return '<span>' + d + '</span>'; }).join('') + '</div><div class="dp-grid" role="grid">';
      var lead = (new Date(y, mo, 1).getDay() + 6) % 7, today = day(new Date());
      for (var n = 0; n < 42; n++) {
        var d = new Date(y, mo, 1 - lead + n), cls = 'dp-day';
        if (d.getMonth() !== mo) cls += ' out';
        if (same(d, today)) cls += ' today';
        if (same(d, st.sel)) cls += ' sel';
        h += '<button type="button" class="' + cls + '" data-d="' + iso(d) + '" tabindex="' + (same(d, st.focus) ? 0 : -1) + '"' +
             (disabled(d) ? ' disabled' : '') + ' aria-label="' + d.getDate() + ' ' + MONTHS[d.getMonth()] + ' ' + d.getFullYear() + '"' +
             (same(d, st.sel) ? ' aria-pressed="true"' : '') + '>' + d.getDate() + '</button>';
      }
      h += '</div>';
      if (st.withTime) {
        var h12 = st.h % 12 || 12, mins = [];
        for (var k = 0; k < 60; k += 5) mins.push(k);
        if (mins.indexOf(st.m) < 0) { mins.push(st.m); mins.sort(function (a, b) { return a - b; }); }
        h += '<div class="dp-time"><select data-t="h" aria-label="Hour">';
        for (var x = 1; x <= 12; x++) h += '<option value="' + x + '"' + (x === h12 ? ' selected' : '') + '>' + x + '</option>';
        h += '</select><span aria-hidden="true">:</span><select data-t="m" aria-label="Minute">' +
             mins.map(function (v) { return '<option value="' + v + '"' + (v === st.m ? ' selected' : '') + '>' + pad(v) + '</option>'; }).join('') +
             '</select><div class="dp-ampm"><button type="button" data-a="am" class="' + (st.h < 12 ? 'on' : '') + '">AM</button>' +
             '<button type="button" data-a="pm" class="' + (st.h >= 12 ? 'on' : '') + '">PM</button></div></div>';
      }
      h += '<div class="dp-foot"><button type="button" class="dp-link" data-a="today">' + (st.withTime ? 'Now' : 'Today') + '</button>' +
           (st.canClear ? '<button type="button" class="dp-link" data-a="clear">Clear</button>' : '') +
           (st.withTime ? '<button type="button" class="btn primary sm" data-a="done">Done</button>' : '') + '</div>';
    }
    pop.innerHTML = h;
    place();
    if (st.mode === 'days' && st.refocus) { var f = pop.querySelector('.dp-day[tabindex="0"]'); if (f) f.focus({ preventScroll: true }); }
  }

  function write() {
    if (!st.sel) st.sel = day(st.focus);
    owner.value = st.withTime ? iso(st.sel) + 'T' + pad(st.h) + ':' + pad(st.m) : iso(st.sel);
    fire(owner);
  }

  function onClick(e) {
    var b = e.target.closest('[data-a],[data-d]');
    if (!b || !pop.contains(b)) return;
    st.refocus = false;
    if (b.dataset.d) {
      var d = parse(b.dataset.d);
      st.sel = d; st.focus = d; st.view = new Date(d.getFullYear(), d.getMonth(), 1);
      write();
      if (st.withTime) { st.refocus = true; render(); } else close(true);
      return;
    }
    var a = b.dataset.a, y = st.view.getFullYear(), mo = st.view.getMonth();
    if (a === 'prev' || a === 'next') {
      st.view = new Date(y, mo + (a === 'next' ? 1 : -1), 1);
      st.focus = new Date(st.view.getFullYear(), st.view.getMonth(), Math.min(st.focus.getDate(), 28));
    } else if (a === 'prev-year' || a === 'next-year') st.view = new Date(y + (a === 'next-year' ? 1 : -1), mo, 1);
    else if (a === 'to-months') st.mode = 'months';
    else if (a === 'to-days') st.mode = 'days';
    else if (a === 'month') { st.view = new Date(y, +b.dataset.m, 1); st.focus = new Date(y, +b.dataset.m, Math.min(st.focus.getDate(), 28)); st.mode = 'days'; }
    else if (a === 'am') { st.h = st.h % 12; write(); }
    else if (a === 'pm') { st.h = st.h % 12 + 12; write(); }
    else if (a === 'today') {
      var n = new Date(); st.sel = day(n); st.focus = day(n); st.view = new Date(n.getFullYear(), n.getMonth(), 1);
      if (st.withTime) { st.h = n.getHours(); st.m = n.getMinutes(); write(); } else { write(); close(true); return; }
    } else if (a === 'clear') { owner.value = ''; fire(owner); close(true); return; }
    else if (a === 'done') { close(true); return; }
    render();
  }

  function onChange(e) {
    var t = e.target.dataset && e.target.dataset.t;
    if (!t) return;
    var v = +e.target.value;
    if (t === 'h') st.h = (v % 12) + (st.h >= 12 ? 12 : 0); else st.m = v;
    write();
  }

  function onKey(e) {
    if (!e.target.matches || !e.target.matches('.dp-day')) return;
    var f = st.focus, next = null;
    if (e.key === 'ArrowLeft') next = new Date(f.getFullYear(), f.getMonth(), f.getDate() - 1);
    else if (e.key === 'ArrowRight') next = new Date(f.getFullYear(), f.getMonth(), f.getDate() + 1);
    else if (e.key === 'ArrowUp') next = new Date(f.getFullYear(), f.getMonth(), f.getDate() - 7);
    else if (e.key === 'ArrowDown') next = new Date(f.getFullYear(), f.getMonth(), f.getDate() + 7);
    else if (e.key === 'PageUp') next = new Date(f.getFullYear(), f.getMonth() - 1, Math.min(f.getDate(), 28));
    else if (e.key === 'PageDown') next = new Date(f.getFullYear(), f.getMonth() + 1, Math.min(f.getDate(), 28));
    if (!next) return;
    e.preventDefault();
    st.focus = next; st.view = new Date(next.getFullYear(), next.getMonth(), 1); st.refocus = true; render();
  }

  document.addEventListener('mousedown', function (e) {
    if (pop && !pop.contains(e.target) && !(owner && owner.parentNode.contains(e.target))) close(false);
  });
  document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && pop) { e.preventDefault(); close(true); } });
  window.addEventListener('resize', place);
  window.addEventListener('scroll', function (e) { if (pop && !pop.contains(e.target)) place(); }, true);

  document.querySelectorAll('input[type="date"], input[type="datetime-local"]').forEach(enhance);
})();
