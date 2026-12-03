// Widgets added by XDDocK: dice, habit streak and scoreboard. They need no data from the agent; each keeps its own
// state on the phone, under a key made of the page and widget ids like the counter and the checklist.
import { LOCALE, en, h, haptic, store, tp } from '../main.js';
import { W } from '../registry.js';

const clamp = (value, low, high, fallback) => {
  const n = Number.parseInt(value, 10);
  return Number.isFinite(n) ? Math.min(high, Math.max(low, n)) : fallback;
};

/** A whole number from 1 to sides, without the bias of a plain modulo. */
function rollDie(sides) {
  const limit = Math.floor(0x100000000 / sides) * sides;
  const buffer = new Uint32Array(1);
  for (let attempt = 0; attempt < 16; attempt++) {
    try { crypto.getRandomValues(buffer); } catch (_) { break; }
    if (buffer[0] < limit) return (buffer[0] % sides) + 1;
  }
  return Math.floor(Math.random() * sides) + 1;
}

W.dice = {
  needs: ['tick'],
  create(box, { o }) {
    const SIDES = [2, 4, 6, 8, 10, 12, 20, 100];
    const sides = SIDES.includes(Number(o.sides)) ? Number(o.sides) : 6;
    const count = clamp(o.count, 1, 6, 2);
    const coin = sides === 2;
    const faces = h('div', 'dc-faces'), total = h('div', 'dc-total', tp('Tap to roll'));
    box.style.setProperty('--q', o.color || '#f472b6');
    box.append(h('div', 'w-title', o.label || en(coin ? 'Coin flip' : 'Dice')), faces, total);
    const face = (value) => h('span', 'dc-die', coin ? tp(value === 1 ? 'Heads' : 'Tails') : value);
    faces.replaceChildren(...Array.from({ length: count }, () => h('span', 'dc-die idle', coin ? '?' : sides)));
    box.addEventListener('click', () => {
      haptic();
      const values = Array.from({ length: count }, () => rollDie(sides));
      faces.replaceChildren(...values.map(face));
      // restart the roll animation on every tap
      faces.classList.remove('roll');
      void faces.offsetWidth;
      faces.classList.add('roll');
      if (coin) total.textContent = count > 1 ? `${tp('Heads')}: ${values.filter((v) => v === 1).length} / ${count}` : '';
      else total.textContent = count > 1 ? `${tp('Total')}: ${values.reduce((a, b) => a + b, 0)}` : `d${sides}`;
    });
    return { update() {} };
  },
};

const dayKey = (date) => `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
const daysAgo = (n) => { const d = new Date(); d.setHours(12, 0, 0, 0); d.setDate(d.getDate() - n); return d; };

/** Days in a row up to today; a streak whose last day is yesterday still counts until today ends. */
export function habitStreak(days, today = 0) {
  let n = 0, i = days[dayKey(daysAgo(today))] ? today : today + 1;
  while (days[dayKey(daysAgo(i))]) { n++; i++; }
  return n;
}

W.habit = {
  needs: ['tick'],
  create(box, { o, page, w }) {
    const key = `hb:${page.id}/${w.id}`;
    const saved = store.get(key, null);
    const days = saved && typeof saved.days === 'object' && saved.days ? saved.days : {};
    const num = h('div', 'hb-n'), unit = h('div', 'hb-u'), week = h('div', 'hb-week');
    box.style.setProperty('--q', o.color || '#34d399');
    box.append(h('div', 'w-title', o.label || en('Habit')), h('div', 'hb-main', num, unit), week);
    let shown = '';
    const render = () => {
      const today = dayKey(daysAgo(0));
      shown = today;
      const streak = habitStreak(days);
      num.textContent = streak;
      unit.textContent = tp(streak === 1 ? 'day in a row' : 'days in a row');
      box.classList.toggle('done', !!days[today]);
      week.replaceChildren(...Array.from({ length: 7 }, (_, i) => {
        const date = daysAgo(6 - i);
        const dot = h('span', 'hb-d' + (days[dayKey(date)] ? ' on' : '') + (i === 6 ? ' today' : ''),
          date.toLocaleDateString(LOCALE, { weekday: 'narrow' }));
        return dot;
      }));
    };
    box.addEventListener('click', () => {
      haptic();
      const today = dayKey(daysAgo(0));
      if (days[today]) delete days[today]; else days[today] = 1;
      // a year and a bit is enough for any streak the widget can show
      const oldest = dayKey(daysAgo(400));
      for (const day of Object.keys(days)) if (day < oldest) delete days[day];
      store.set(key, { days });
      render();
    });
    render();
    // the panel is not rebuilt at midnight: the week row and "done today" move on by themselves
    return { update() { if (dayKey(daysAgo(0)) !== shown) render(); } };
  },
};

W.scoreboard = {
  needs: ['tick'],
  create(box, { o, page, w }) {
    const key = `sc:${page.id}/${w.id}`;
    const saved = store.get(key, null);
    const score = [clamp(saved?.a, 0, 9999, 0), clamp(saved?.b, 0, 9999, 0)];
    const target = clamp(o.target, 0, 9999, 0);
    const names = [tp(o.left || 'Home'), tp(o.right || 'Guest')];
    const colours = [o.leftColor || '#38bdf8', o.rightColor || '#fb923c'];
    const reset = h('button', 'mini-btn', tp('Reset'));
    const sides = [0, 1].map((i) => {
      const value = h('div', 'sc-n'), minus = h('button', 'sc-minus', '−');
      const side = h('div', 'sc-side', h('div', 'sc-name', names[i]), value, minus);
      side.style.setProperty('--q', colours[i]);
      minus.setAttribute('aria-label', names[i] + ' −1');
      minus.addEventListener('click', (e) => { e.stopPropagation(); haptic(); set(i, score[i] - 1); });
      side.addEventListener('click', () => { haptic(); set(i, score[i] + 1); });
      return { side, value };
    });
    const render = () => {
      sides.forEach(({ side, value }, i) => {
        value.textContent = score[i];
        side.classList.toggle('win', target > 0 && score[i] >= target && score[i] > score[1 - i]);
      });
    };
    function set(i, n) {
      score[i] = Math.min(9999, Math.max(0, n));
      store.set(key, { a: score[0], b: score[1] });
      render();
    }
    reset.addEventListener('click', () => { haptic(); score[0] = score[1] = 0; store.set(key, { a: 0, b: 0 }); render(); });
    box.append(h('div', 'w-title', o.label || en('Scoreboard'), reset), h('div', 'sc-row', sides[0].side, h('div', 'sc-sep', ':'), sides[1].side));
    render();
    return { update() {} };
  },
};
