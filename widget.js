// Chernivtsi widget module (API 1)
// Scriptable: glass Home Screen widget in small and medium sizes. Default outage group: 12.
// Widget Parameter can override the group with a number from 1 to 12.
const DEFAULT_GROUP = 12;
const APP_NAME = "Фаза";
const CITY_NAME = "Чернівці";
const GLASS_STYLE = true;
const OFFICIAL_URL = "https://oblenergo.cv.ua/shutdowns/";
const FALLBACK_URL = "https://raw.githubusercontent.com/chaichuk/UA-power-outages-monitor/main/artifacts/chernivtsi.json";
const COLORS = {on: "55D6A0", off: "FF7979", possible: "F5C66B", unknown: "64748B"};
const LABELS = {on: "Заживлено", off: "Відключення", possible: "Можливо заживлено", unknown: "Немає даних"};

function kyivParts(value) {
  const parts = new Intl.DateTimeFormat("en-GB", {
    timeZone: "Europe/Kyiv", year: "numeric", month: "2-digit", day: "2-digit",
    hour: "2-digit", minute: "2-digit", hourCycle: "h23"
  }).formatToParts(new Date(value));
  const p = Object.fromEntries(parts.map(x => [x.type, x.value]));
  return {date: `${p.year}-${p.month}-${p.day}`, time: `${p.hour}:${p.minute}`,
    slot: Number(p.hour) * 2 + Math.floor(Number(p.minute) / 30)};
}

function kyivTimestamp(date, time) {
  const wall = Date.parse(`${date}T${time}:00Z`);
  if (!Number.isFinite(wall)) throw new Error("Invalid date/time");
  let result = wall;
  for (let i = 0; i < 2; i++) {
    const p = kyivParts(result);
    result += wall - Date.parse(`${p.date}T${p.time}:00Z`);
  }
  return result;
}

function plain(html) {
  return html.replace(/<[^>]*>/g, " ").replace(/&nbsp;|&#160;/g, " ").trim();
}

function shiftDate(date, days) {
  const value = new Date(`${date}T12:00:00Z`);
  value.setUTCDate(value.getUTCDate() + days);
  return value.toISOString().slice(0, 10);
}

function parseOfficial(html, group, now, expectedDate = kyivParts(now).date) {
  const table = html.match(/<div\b[^>]*\bid=["']gsv["'][^>]*>([\s\S]*)/i);
  if (!table) {
    if (/class=["'][^"']*wrap_article_v2_emergency\b/i.test(html)) {
      return {date: expectedDate, emergency: true, source: "official",
        sourceAt: now, cells: Array(48).fill("unknown")};
    }
    throw new Error("Official schedule is unavailable");
  }
  const dateMatch = table[1].match(/<ul\b[^>]*>\s*<p\b[^>]*>\s*(\d{2})\.(\d{2})\.(\d{4})/i);
  const updated = html.match(/<[^>]+\bid=["']gsv_a["'][^>]*>([\s\S]*?)<\/div>/i);
  const sourceTime = updated && plain(updated[1]).match(/\b([01]?\d|2[0-3]):([0-5]\d)\b/);
  const row = table[1].match(new RegExp(`<div\\b[^>]*\\bid=["']inf${group}["'][^>]*>([\\s\\S]*?)<\\/div>`, "i"));
  const axis = table[1].match(/<\/ul>\s*<div\b[^>]*>\s*<p\b[^>]*>([\s\S]*?)<\/p>/i);
  if (!dateMatch || !row || !axis || !sourceTime) throw new Error("Official page format changed");
  const date = `${dateMatch[3]}-${dateMatch[2]}-${dateMatch[1]}`;
  if (date !== expectedDate) throw new Error("Official schedule is not for today/requested date");
  const hours = [...axis[1].matchAll(/<b\b[^>]*>\s*(\d{1,2})\s*<em\b[^>]*>:00<\/em>\s*<\/b>/gi)]
    .map(m => Number(m[1]));
  if (hours.length && hours[hours.length - 1] === 0) hours.pop();
  if (!hours.length || hours.some((h, i) => h !== hours[0] + i) || hours[hours.length - 1] !== 23) {
    throw new Error("Unexpected official time axis");
  }
  const tokens = [...row[1].matchAll(/<(u|o|s)\b[^>]*>([^<]*)<\/\1>/gi)];
  if (tokens.length !== hours.length * 2) throw new Error("Incomplete official schedule row");
  const cells = Array(48).fill("unknown");
  const tags = {u: "on", o: "off", s: "possible"};
  const words = {u: "З", o: "В", s: "МЗ"};
  tokens.forEach((m, i) => {
    const tag = m[1].toLowerCase();
    if (plain(m[2]).toUpperCase() !== words[tag]) throw new Error("Unknown official status");
    cells[hours[0] * 2 + i] = tags[tag];
  });
  // The next-day page reports today's publication time, not a timestamp tomorrow.
  const sourceAt = kyivTimestamp(kyivParts(now).date, `${sourceTime[1].padStart(2, "0")}:${sourceTime[2]}`);
  if (sourceAt > now + 300000) throw new Error("Official update time is in the future");
  return {date, cells, emergency: false, source: "official", sourceAt};
}

function parseFallback(json, group, now) {
  const sourceAt = Date.parse(json.lastUpdated);
  if (!Number.isFinite(sourceAt) || now - sourceAt > 2 * 60 * 60 * 1000 || sourceAt > now + 300000) {
    throw new Error("Community feed is stale");
  }
  const date = kyivParts(now).date;
  const days = Object.entries(json.fact && json.fact.data || {})
    .filter(([ts]) => /^\d+$/.test(ts) && kyivParts(Number(ts) * 1000).date === date);
  if (days.length !== 1) throw new Error("Community schedule is not for today");
  const hours = days[0][1][`GPV${group}`];
  if (!hours || Object.keys(hours).length !== 24) throw new Error("Incomplete community schedule");
  const map = {yes: ["on", "on"], no: ["off", "off"], first: ["off", "on"], second: ["on", "off"]};
  const cells = [];
  for (let h = 1; h <= 24; h++) {
    if (!Object.prototype.hasOwnProperty.call(map, hours[h])) throw new Error("Unknown community status");
    cells.push(...map[hours[h]]);
  }
  return {date, cells, emergency: false, source: "community", sourceAt};
}

function validCache(data, group, now) {
  return data && data.group === group && ["official", "community"].includes(data.source)
    && /^\d{4}-\d{2}-\d{2}$/.test(data.date) && typeof data.emergency === "boolean"
    && Number.isFinite(Date.parse(`${data.date}T12:00:00Z`))
    && new Date(`${data.date}T12:00:00Z`).toISOString().slice(0,10) === data.date
    && Number.isFinite(data.checkedAt) && Number.isFinite(data.sourceAt)
    && data.checkedAt <= now + 300000 && data.sourceAt <= now + 300000 && now - data.checkedAt < 86400000
    && Array.isArray(data.cells) && data.cells.length === 48
    && data.cells.every(s => Object.prototype.hasOwnProperty.call(COLORS, s));
}

function periods(cells) {
  const out = [];
  for (let i = 0; i < cells.length;) {
    const start = i, state = cells[i++];
    while (i < cells.length && cells[i] === state) i++;
    out.push({start, end: i, state});
  }
  return out;
}

function clock(slot) {
  return `${String(Math.floor(slot / 2)).padStart(2, "0")}:${slot % 2 ? "30" : "00"}`;
}

async function download(url) {
  const request = new Request(url);
  request.timeoutInterval = 8;
  request.headers = {"User-Agent": "Mozilla/5.0", "Cache-Control": "no-cache"};
  const body = await request.loadString();
  if (!request.response || request.response.statusCode !== 200) throw new Error("HTTP request failed");
  return body;
}

async function getSchedule(group, now) {
  const fm = FileManager.local();
  const path = fm.joinPath(fm.documentsDirectory(), `chernivtsi-widget-${group}.json`);
  let cached = null;
  try {
    if (fm.fileExists(path)) {
      const saved = JSON.parse(fm.readString(path));
      if (validCache(saved, group, now)) {
        cached = saved;
        if (cached.tomorrow && (!validCache({...cached.tomorrow, group}, group, now)
            || cached.tomorrow.date !== shiftDate(cached.date, 1))) delete cached.tomorrow;
        if (cached.tomorrow && cached.tomorrow.date === kyivParts(now).date) cached = {...cached.tomorrow, group};
      }
    }
  } catch (e) { console.log(`Cache read: ${e.message}`); }
  let data, mainTomorrow;
  const today = kyivParts(now).date;
  const [todayPage, tomorrowPage] = await Promise.allSettled([download(OFFICIAL_URL), download(`${OFFICIAL_URL}?next`)]);
  try {
    if (todayPage.status === "rejected") throw todayPage.reason;
    data = parseOfficial(todayPage.value, group, now);
  } catch (e) {
    console.log(`Official source: ${e.message}`);
    if (todayPage.status === "fulfilled") {
      try { mainTomorrow = parseOfficial(todayPage.value, group, now, shiftDate(today, 1)); }
      catch (_) {} // A malformed or unrelated date must not become tomorrow's schedule.
    }
    // A known emergency must never be overwritten by a binary community schedule.
    if (cached && cached.emergency && cached.date === kyivParts(now).date) {
      return {...cached, cached: true};
    }
    if (mainTomorrow && cached && cached.date === today && cached.source === "official") {
      data = {...cached, cached:true};
    } else try { data = parseFallback(JSON.parse(await download(FALLBACK_URL)), group, now); }
    catch (fallbackError) {
      console.log(`Community source: ${fallbackError.message}`);
      data = cached ? {...cached, cached: true} : null;
    }
  }
  if (mainTomorrow && (!data || data.date !== today)) {
    // Preserve the published future without inventing today's power status.
    data = {date:today, source:"official", sourceAt:now, emergency:false, cells:Array(48).fill("unknown")};
  }
  if (!data) return null;
  if (!data.cached) data = {...data, group, checkedAt: Date.now()};
  // Replace optional future data on every successful read; never retain a withdrawn schedule.
  if (!data.emergency && data.date === kyivParts(now).date) {
    if (mainTomorrow || tomorrowPage.status === "fulfilled") {
      delete data.tomorrow;
      let tomorrow = mainTomorrow;
      if (tomorrowPage.status === "fulfilled") {
        try {
          const next = parseOfficial(tomorrowPage.value, group, now, shiftDate(today, 1));
          if (!tomorrow || next.sourceAt >= tomorrow.sourceAt) tomorrow = next;
        } catch (e) { console.log(`Tomorrow schedule: ${e.message}`); }
      }
      if (tomorrow && !tomorrow.emergency) data.tomorrow = {...tomorrow, checkedAt:Date.now()};
    } else if (cached && cached.date === data.date && cached.tomorrow) {
      data.tomorrow = {...cached.tomorrow, cached:true};
    }
  }
  try { if (!data.cached || mainTomorrow || tomorrowPage.status === "fulfilled") fm.writeString(path, JSON.stringify(data)); }
  catch (e) { console.log(`Cache write: ${e.message}`); }
  return data;
}

function runEnd(cells, start) {
  let end = start + 1;
  while (end < cells.length && cells[end] === cells[start]) end++;
  return end;
}

function outageDurationChange(old, current) {
  if (old.length !== 48 || current.length !== 48) return "";
  let slots = 0;
  for (let i = 0; i < 48; i++) {
    if (old[i] === current[i]) continue;
    // Changes involving missing data or possible supply have no definite duration.
    if (!"+-".includes(old[i]) || !"+-".includes(current[i])) return "";
    slots += current[i] === "-" ? 1 : -1;
  }
  if (!slots) return "";
  const halfHours = Math.abs(slots);
  const duration = [Math.floor(halfHours / 2) ? Math.floor(halfHours / 2) + " год" : "",
    halfHours % 2 ? "30 хв" : ""].filter(Boolean).join(" ");
  return " За день на " + duration + (slots > 0 ? " більше" : " менше") + " планових відключень.";
}

function describeChange(changes, old, current, start, today) {
  const label = today ? "Сьогодні" : "Завтра";
  if (current === "emergency") {
    changes.push(label + " · аварійні відключення. Час заживлення невідомий.");
    return;
  }
  if (/^[+]+$/.test(current.substring(start)) && !(old.length === 48 && old.substring(start) === current.substring(start))) {
    changes.push(today ? "До кінця дня відключень не планують." : "Завтра без планових відключень.");
    return;
  }
  if (old.length !== 48) {
    const action = old === "emergency" ? "Плановий графік відновлено." : "Опубліковано графік.";
    const off = current.indexOf("-", start);
    changes.push(label + " · " + action + (off < 0 ? "" : " Відключення за графіком: " + clock(off) + "–" + clock(runEnd(current, off)) + "."));
    return;
  }
  // Compare whole outages even when other periods in the day are unchanged.
  const outages = cells => Array.from(cells.matchAll(/-+/g), match => ({
    start: match.index, end: match.index + match[0].length
  })).filter(period => period.end > start);
  const before = outages(old), after = outages(current);
  const unmatched = (periods, other) => periods.filter(p =>
    !other.some(q => p.start === q.start && p.end === q.end));
  const removed = unmatched(before, after), added = unmatched(after, before);
  if (removed.length === 1 && added.length === 1) {
    const from = removed[0], to = added[0];
    const first = Math.min(from.start, to.start), end = Math.max(from.end, to.end);
    // Only pair isolated windows with known states and no intervening outage.
    const isolated = cells => /^[+]*-+[+]*$/.test(cells.slice(first, end));
    const earlierChanges = old.slice(start, first) !== current.slice(start, first);
    if (first >= start && !earlierChanges && isolated(old) && isolated(current)
        && from.start !== to.start && from.end !== to.end) {
      const direction = to.start < from.start ? "раніше" : "пізніше";
      changes.push(label + " · Відключення перенесли на " + clock(to.start) + "–" + clock(to.end)
        + ". Було " + clock(from.start) + "–" + clock(from.end) + ". Початок " + direction + ".");
      return;
    }
  }
  for (let i = start; i < 48;) {
    const was = old.substring(i, i + 1);
    const now = current.substring(i, i + 1);
    if (was === now) { i++; continue; }
    const end = Math.min(runEnd(old, i), runEnd(current, i));
    const boundary = i === 0 || old.charAt(i - 1) !== old.charAt(i) || current.charAt(i - 1) !== current.charAt(i);
    const range = clock(i) + "–" + clock(end);
    let detail;
    if (boundary && was === "-" && now === "+" && end < 48 && old.charAt(end) === '+' && i > 0 && old.charAt(i - 1) === '-' && current.charAt(i - 1) === '-') {
      detail = "Світло повернеться раніше: о " + clock(i) + " замість " + clock(end) + ".";
    } else if (boundary && was === "+" && now === "-" && i > 0 && old.charAt(i - 1) === '-' && current.charAt(i - 1) === '-' && end < 48 && current.charAt(end) === '+') {
      detail = "Світло повернеться пізніше: о " + clock(end) + " замість " + clock(i) + ".";
    } else if (boundary && was === "-" && now === "+" && end < 48 && current.charAt(end) === '-' && (i === 0 || old.charAt(i - 1) !== '-')) {
      detail = "Відключення почнеться пізніше: о " + clock(end) + " замість " + clock(i) + ".";
    } else if (boundary && was === "+" && now === "-" && end < 48 && old.charAt(end) === '-' && (i === 0 || current.charAt(i - 1) !== '-')) {
      detail = "Відключення почнеться раніше: о " + clock(i) + " замість " + clock(end) + ".";
    } else if (now === "+") {
      detail = range + " має бути світло." + (was === "-" ? " Відключення на цей час скасовано." : "");
    } else if (now === "-") {
      const previousState = {"+": "було заплановане світло", "~": "було можливе заживлення", "?": "не було даних"};
      detail = range + " заплановано відключення. Раніше на цей час " + previousState[was] + ".";
    } else if (now === "~") {
      detail = range + " можливе заживлення.";
    } else {
      detail = range + " поки немає даних.";
    }
    changes.push(label + " · " + detail);
    i = end;
  }
}

async function notifyScheduleChange(data, group, now) {
  if (!data) return;
  try {
    const fm = FileManager.local();
    const key = `official-${group}`;
    const path = fm.joinPath(fm.documentsDirectory(), `chernivtsi-notifications-${key}.json`);
    let previous = {};
    try {
      if (fm.fileExists(path)) {
        const saved = JSON.parse(fm.readString(path));
        if (saved && typeof saved === "object" && !Array.isArray(saved)
            && Object.values(saved).every(day => typeof day.emergency === "boolean"
              && Array.isArray(day.cells) && day.cells.length === 48
              && day.cells.every(cell => Object.prototype.hasOwnProperty.call(COLORS, cell)))) previous = saved;
      }
    } catch (e) { console.log(`Notification state: ${e.message}`); }
    const {date: today, slot} = kyivParts(now);
    const tomorrow = shiftDate(today, 1);
    const next = Object.fromEntries(Object.entries(previous).filter(([date]) => date >= today && date <= tomorrow));
    const changes = [];
    let fresh = false;
    for (const day of [data, data.tomorrow]) {
      if (!day || day.cached || day.source !== "official"
          || ![today, tomorrow].includes(day.date) || !Array.isArray(day.cells)
          || day.cells.length !== 48 || !day.cells.every(cell => Object.prototype.hasOwnProperty.call(COLORS, cell))
          || (!day.emergency && day.cells.every(cell => cell === "unknown"))) continue;
      fresh = true;
      const before = previous[day.date];
      // The official page may omit elapsed hours; that is not a schedule revision.
      const cells = day.cells.map((cell, i) => day.date === today
        && i < slot && cell === "unknown" && before ? before.cells[i] : cell);
      const snapshot = {emergency: !!day.emergency, cells};
      const encode = entry => entry.emergency ? "emergency" : entry.cells.map(cell =>
        ({on: "+", off: "-", possible: "~", unknown: "?"})[cell]).join("");
      const old = before ? encode(before) : "";
      const current = encode(snapshot);
      if (old !== current) {
        const includePublication = day.date === tomorrow && !before && changes.length > 0;
        const first = changes.length;
        describeChange(changes, old, current, day.date === today ? slot : 0, day.date === today);
        if (changes.length > first) changes[first] += outageDurationChange(old, current);
        if (includePublication) changes[0] += "\n" + changes.pop();
      }
      next[day.date] = snapshot;
    }
    if (!fresh) return;
    if (Object.keys(previous).length && changes.length) {
      const notification = new Notification();
      notification.identifier = `chernivtsi-schedule-${key}`;
      notification.title = `Група ${group} · зміна графіка`;
      notification.body = changes[0];
      notification.sound = "default";
      notification.openURL = `scriptable:///run?scriptName=${encodeURIComponent(Script.name())}&group=${group}`;
      await notification.schedule();
    }
    fm.writeString(path, JSON.stringify(next));
  } catch (e) { console.log(`Schedule notification: ${e.message}`); }
}

function nextDayCells(data) {
  const day = data && data.tomorrow;
  return day && !day.emergency && day.date === shiftDate(data.date, 1)
    && Array.isArray(day.cells) && day.cells.length === 48
    && day.cells.every(s => Object.prototype.hasOwnProperty.call(COLORS,s)) ? day.cells : null;
}

function scheduleQuality(data) {
  if (!nextDayCells(data)) return data;
  const day = data.tomorrow;
  return {...data, cached:!!(data.cached || day.cached),
    sourceAt:Math.min(data.sourceAt,day.sourceAt), checkedAt:Math.min(data.checkedAt,day.checkedAt)};
}

function themeColor(light, dark) {
  return Color.dynamic(new Color(light), new Color(dark));
}

let systemTimeFormatter;
function displayTimes(value) {
  if (!/\b(?:[01]\d|2[0-4]):[0-5]\d\b/.test(value)) return value;
  if (!systemTimeFormatter) {
    systemTimeFormatter = new DateFormatter();
    systemTimeFormatter.useNoDateStyle();
    systemTimeFormatter.useShortTimeStyle();
  }
  return value.replace(/\b([01]\d|2[0-4]):([0-5]\d)\b/g, (_, hour, minute) => {
    // Format Kyiv clock components, without converting them to the phone's timezone.
    const wall = new Date(2000, 0, 15, Number(hour), Number(minute));
    return systemTimeFormatter.string(wall).replace(/[\u00a0\u202f]/g, " ");
  });
}

function addText(container, value, size, color, bold = false) {
  let displayed = displayTimes(value);
  if (displayed.length > 30) displayed = displayed.replace(" · можливе світло", " · можливо");
  if (size >= 29 && displayed.length > 5) size = Math.min(size, 31);
  if (size === 20 && displayed.length > 8) size = 16;
  const text = container.addText(displayed);
  text.font = bold ? Font.semiboldSystemFont(size) : Font.systemFont(size);
  text.textColor = color;
  text.lineLimit = 1;
  text.minimumScaleFactor = 0.8;
  return text;
}

function addCheckedTime(container, checkedAt, color) {
  const row = container.addStack();
  row.centerAlignContent();
  row.spacing = 3;
  const symbol = SFSymbol.named("arrow.clockwise");
  if (symbol) {
    const icon = row.addImage(symbol.image);
    icon.imageSize = new Size(9, 9);
    icon.tintColor = color;
  } else addText(row, "↻", 10, color);
  addText(row, kyivParts(checkedAt).time, 9, color);
}

function timelineX(fraction, width = 600) {
  return width * (16 + fraction * 568) / 600;
}

const DAY_COLORS = {on:"72C69B", off:"DC8587", possible:"CFB879", unknown:"707986"};

function timeline(cells, time) {
  const ctx = new DrawContext();
  const barHeight = 12, inset = 4;
  ctx.size = new Size(600, barHeight + inset * 2);
  ctx.opaque = false;
  ctx.respectScreenScale = true;
  function fillBarSpan(x, width) {
    if (width <= 0) return;
    const r = barHeight / 2, end = x + width;
    if (x >= r && end <= 600 - r) {
      ctx.fillRect(new Rect(x, inset, width, barHeight));
      return;
    }
    // Clip colored spans to the rounded outer ends.
    const xs = [x];
    for (const start of [0, 600 - r]) {
      for (let i = 0; i <= 12; i++) {
        const px = start + r * i / 12;
        if (px > x && px < end) xs.push(px);
      }
    }
    xs.push(end);
    const top = px => r - Math.sqrt(Math.max(0, r * r - (Math.min(px, 600 - px, r) - r) ** 2));
    const path = new Path();
    path.move(new Point(x, inset + top(x)));
    for (const px of xs.slice(1)) path.addLine(new Point(px, inset + top(px)));
    for (const px of xs.slice().reverse()) path.addLine(new Point(px, inset + barHeight - top(px)));
    path.closeSubpath();
    ctx.addPath(path);
    ctx.fillPath();
  }
  periods(cells).forEach(({start, end, state}) => {
    const x = start === 0 ? 0 : timelineX(start / 48);
    const right = end === 48 ? 600 : timelineX(end / 48);
    ctx.setFillColor(new Color(DAY_COLORS[state]));
    fillBarSpan(x, right - x);
  });
  return ctx.getImage();
}

function timelineRuler() {
  const ctx = new DrawContext();
  ctx.size = new Size(600, 10);
  ctx.opaque = false;
  ctx.respectScreenScale = true;
  const color = new Color(config.runsInApp && Device.isUsingDarkAppearance() ? "B5BDCD" : "5D6370");
  ctx.setFillColor(color);
  for (let i = 0; i <= 8; i++) {
    const x = timelineX(i / 8);
    ctx.fillRect(new Rect(x - 1, 2, 2, 5));
  }
  return ctx.getImage();
}

function scheduleView(cells, slot) {
  const state = cells[slot];
  const remaining = periods(cells).filter(x => x.end > slot);
  const current = remaining[0];
  const future = remaining.slice(1);
  const possible = remaining.find(x => x.state === "possible");
  const following = possible ? `${clock(possible.start)}–${clock(possible.end)} · можливе світло` : "";
  if (state === "unknown") return {state, headline:"Графік на цей час", value:"Немає даних", detail:"Перевірте пізніше", following};
  if (state === "on") {
    const next = future[0];
    if (!next) return {state, headline:"До кінця дня", value:"Без відключень", detail:"", following, clearToday:true};
    const headlines = {off:"Наступне відключення", possible:"Невизначений період", unknown:"Дані відсутні з"};
    return {state, headline:headlines[next.state], value:clock(next.start), detail:`до ${clock(next.end)}`, following};
  }
  // An unknown interval interrupts any prediction of restoration beyond it.
  const next = future.find(x => x.state === "on" || x.state === "unknown");
  if (next) return {state, headline:next.state === "on" ? "Планове заживлення" : "Дані відсутні з",
    value:clock(next.start), detail:state === "off" ? `відключено до ${clock(current.end)}` : "", following};
  return {state, headline:state === "off" ? "Відключення" : "Час заживлення",
    value:state === "off" && current.end === 48 ? "До 24:00" : "Невідомо", detail:"Далі немає прогнозу", following};
}

function eventView(cells, slot, tomorrow = null) {
  const view = scheduleView(cells, slot);
  const ranges = periods(tomorrow ? cells.concat(tomorrow) : cells);
  const current = ranges.findIndex(p => p.start <= slot && p.end > slot);
  const index = view.state === "unknown" ? -1 : view.state === "on" ? current + 1 : current;
  const primary = ranges[index];
  const following = primary && primary.state !== "unknown" ? ranges[index + 1] : null;
  const labels = {on:"заживлення", off:"відключення", possible:"можливе заживлення", unknown:"немає даних"};
  let headline = view.state === "off" ? "Відключення триває" : view.state === "possible" ? "Невизначений період" : view.headline;
  if (tomorrow && primary) {
    if (view.state === "on") headline = {off:"Наступне відключення",possible:"Невизначений період",unknown:"Дані відсутні з"}[primary.state] || headline;
    headline += primary.start >= 48 ? " · завтра" : primary.end > 48 ? " · до завтра" : "";
  }
  const rangeClock = end => clock(end > 48 ? end % 48 || 48 : end);
  const followingDay = following && following.start >= 48 ? " завтра" : following && following.end > 48 ? " до завтра" : "";
  return {...view, headline, value:primary ? clock(primary.start % 48) : view.value,
    detail:primary ? rangeClock(primary.end) : view.detail,
    following:following ? `Потім ${clock(following.start % 48)} – ${rangeClock(following.end)}${followingDay} · ${labels[following.state]}` : ""};
}

function timelineGraphic(cells, time) {
  const bar = timeline(cells, time), ruler = timelineRuler();
  const barHeight = 600 * bar.size.height / bar.size.width;
  const rulerHeight = 600 * ruler.size.height / ruler.size.width;
  const ctx = new DrawContext();
  ctx.size = new Size(600, barHeight + rulerHeight);
  ctx.opaque = false;
  ctx.respectScreenScale = true;
  ctx.drawImageInRect(bar, new Rect(0, 0, 600, barHeight));
  ctx.drawImageInRect(ruler, new Rect(0, barHeight, 600, rulerHeight));
  return ctx.getImage();
}

function timelineMarker(graphic, time, rulerHeight = 10) {
  const ctx = new DrawContext();
  const height = 600 * graphic.size.height / graphic.size.width;
  ctx.size = new Size(600, height);
  ctx.opaque = false;
  ctx.respectScreenScale = true;
  const [hour, minute] = time.split(":").map(Number);
  const x = timelineX((hour + minute / 60) / 24);
  ctx.setFillColor(new Color("FFFFFF"));
  ctx.fillRect(new Rect(x - 1.5, 0, 3, height - rulerHeight));
  return ctx.getImage();
}

function dialPoint(size, slot, offset = 0) {
  const side = Math.min(size.width, size.height);
  // shortcut: calibrated to the mirrored 177 pt square, taper the reduction on narrower screens.
  const inset = 8 + Math.min(9, Math.max(0, Math.round((side - 141) / 4)));
  const radius = side / 2 - inset + offset;
  const angle = slot / 48 * 2 * Math.PI;
  return new Point(size.width / 2 + Math.sin(angle) * radius, size.height / 2 - Math.cos(angle) * radius);
}

function scheduleDial(cells, size) {
  const ctx = new DrawContext();
  ctx.size = size;
  ctx.opaque = false;
  ctx.respectScreenScale = true;
  ctx.setLineWidth(4.5);
  for (const {start, end, state} of periods(cells)) {
    const arc = new Path();
    arc.move(dialPoint(size, start));
    for (let slot = start + 0.5; slot <= end; slot += 0.5) arc.addLine(dialPoint(size, slot));
    ctx.addPath(arc);
    ctx.setStrokeColor(new Color(DAY_COLORS[state]));
    ctx.strokePath();
  }
  return ctx.getImage();
}

function addDialContent(dial, time) {
  const {width, height} = dial.size;
  const [hour, minute] = time.split(":").map(Number);
  const slot = hour * 2 + minute / 30;
  const center = dialPoint(dial.size, slot);
  const markerSize = 10;
  const x = center.x - markerSize / 2;
  const y = center.y - markerSize / 2;
  const ctx = new DrawContext();
  ctx.size = new Size(markerSize, markerSize);
  ctx.opaque = false;
  ctx.respectScreenScale = true;
  const start = dialPoint(dial.size, slot, -3.5);
  const end = dialPoint(dial.size, slot, 3.5);
  const hand = new Path();
  hand.move(new Point(start.x - x, start.y - y));
  hand.addLine(new Point(end.x - x, end.y - y));
  ctx.setStrokeColor(new Color("FFFFFF"));
  ctx.setLineWidth(1.8);
  ctx.addPath(hand);
  ctx.strokePath();

  // Keep the tinted image in a margin around the native text so the theme can update it.
  const verticalMargin = (height - 96) / 2;
  const vertical = y + markerSize <= verticalMargin || y >= height - verticalMargin;
  const first = vertical ? center.y < height / 2 : center.x < width / 2;
  const margin = vertical ? verticalMargin : Math.ceil(Math.max(19, first ? x + markerSize : width - x));
  if (vertical) dial.layoutVertically();
  const marginSize = vertical ? new Size(width, margin) : new Size(margin, height);
  const before = dial.addStack();
  before.size = marginSize;
  const content = dial.addStack();
  content.layoutVertically();
  content.size = vertical ? new Size(width, height - 2 * margin) : new Size(width - 2 * margin, height);
  const after = dial.addStack();
  after.size = marginSize;

  (first ? after : before).addSpacer();
  const edge = first ? before : after;
  const left = x - (!vertical && !first ? width - margin : 0);
  const top = y - (vertical && !first ? height - margin : 0);
  edge.setPadding(top, left, Math.max(0, marginSize.height - top - markerSize), Math.max(0, marginSize.width - left - markerSize));
  const marker = edge.addImage(ctx.getImage());
  marker.imageSize = ctx.size;
  marker.tintColor = themeColor("181B23", "FFFFFF");
  return content;
}

function addCenteredText(stack, value, size, color, bold = false) {
  const row = stack.addStack();
  row.addSpacer();
  const text = addText(row, value, size, color, bold);
  row.addSpacer();
  return text;
}

function addPowerBadge(row, state, color, small = false) {
  const names = small ? {on:"Є", off:"Нема", possible:"Можливо", unknown:"Невідомо"}
    : {on:"Є світло", off:"Нема світла", possible:"Зараз буде", unknown:"Немає даних"};
  const badge = row.addStack();
  badge.centerAlignContent();
  badge.spacing = 5;
  const symbol = SFSymbol.named({on:"bolt.fill", off:"bolt.slash.fill", possible:"bolt.fill", unknown:"questionmark.circle"}[state]);
  if (symbol) {
    const icon = badge.addImage(symbol.image);
    icon.imageSize = small ? new Size(10, 13) : new Size(12, 14);
    icon.tintColor = color;
  }
  addText(badge, names[state], small ? 13 : 14, color, true);
}

function nextRefreshAt(data, now) {
  const current = kyivParts(now);
  const midnight = kyivTimestamp(shiftDate(current.date, 1), "00:00");
  if (!data || data.date !== current.date || data.emergency) return midnight;
  // Walk real half-hour boundaries so the refresh also follows clock changes in Kyiv.
  const halfHour = 30 * 60000;
  const state = data.cells[current.slot];
  for (let boundary = (Math.floor(now / halfHour) + 1) * halfHour; boundary < midnight; boundary += halfHour) {
    if (data.cells[kyivParts(boundary).slot] !== state) return boundary;
  }
  return midnight;
}

function glassReflections(width, height) {
  const ctx = new DrawContext();
  ctx.size = new Size(width, height);
  ctx.opaque = false;
  ctx.respectScreenScale = true;
  // Neutral transparent highlights work with both dynamic background palettes.
  for (let i = 40; i > 0; i--) {
    const scale = i / 40;
    ctx.setFillColor(new Color("FFFFFF", 0.007));
    ctx.fillEllipse(new Rect(width * (0.2 - scale * 0.75), -height * (0.22 + scale * 0.6), width * scale * 1.5, height * scale * 1.2));
    ctx.setFillColor(new Color("DCEAFF", 0.004));
    ctx.fillEllipse(new Rect(width * (1 - scale * 0.7), height * (1.22 - scale * 0.5), width * scale * 1.4, height * scale));
  }
  return ctx.getImage();
}

function lockScreenSchedule(cells, time, tomorrow = null) {
  const [hour, minute] = time.split(":").map(Number);
  const now = hour * 60 + minute, start = hour * 60 - 60, end = start + 360;
  const ranges = periods(tomorrow ? cells.concat(tomorrow) : cells).map(p => ({...p, start:p.start * 30, end:p.end * 30}));
  const current = ranges.find(p => p.start <= now && p.end > now);
  const next = current && current.state !== "unknown" ? ranges.find(p => p.start === current.end) : null;
  const coverage = [{start:-60,end:0,state:"unknown"}, ...ranges, {start:tomorrow ? 2880 : 1440,end:3240,state:"unknown"}];
  const segments = coverage.filter(p => p.end > start && p.start < end)
    .map(p => ({state:p.state, start:Math.max(start,p.start), end:Math.min(end,p.end)}));
  return {now, start, end, current, next, segments, marker:(now - start) / 360};
}

function lockScreenTarget(data, now) {
  const current = kyivParts(now), state = data.cells[current.slot];
  if (state === "unknown") return null;
  const tomorrow = nextDayCells(data), nextDate = shiftDate(data.date, 1);
  const midnight = kyivTimestamp(nextDate, "00:00");
  const end = tomorrow ? kyivTimestamp(shiftDate(nextDate, 1), "00:00") : midnight;
  const wanted = state === "on" ? "off" : "on", halfHour = 30 * 60000;
  let target = null;
  // Walk real boundaries so repeated/skipped Kyiv hours agree with the state shown at that instant.
  for (let at = (Math.floor(now / halfHour) + 1) * halfHour; at < end; at += halfHour) {
    const p = kyivParts(at);
    const cells = p.date === data.date ? data.cells : p.date === nextDate ? tomorrow : null;
    if (!cells || cells[p.slot] === "unknown") {
      return target && at === midnight ? {...target, throughMidnight:true} : target;
    }
    if (target && cells[p.slot] !== wanted) return {...target, endAt:at, endTime:p.time};
    if (!target && cells[p.slot] === wanted) target = {at, time:p.time, state:wanted, endAt:null, endTime:null};
  }
  if (!tomorrow && target) return {...target, throughMidnight:true};
  return target;
}

function addLockScreenTime(container, time, ink) {
  const row = container.addStack();
  row.size = new Size(60, 0);
  row.centerAlignContent();
  // One text element lets the whole clock scale; separate AM/PM siblings truncated its digits on iPhone.
  const text = row.addText(displayTimes(time || "—"));
  text.font = Font.semiboldSystemFont(16);
  text.textColor = ink;
  text.lineLimit = 1;
  text.minimumScaleFactor = 0.65;
  text.centerAlignText();
}

function lockScreenAxis(minute) {
  const hour = (Math.floor(minute / 60) + 24) % 24;
  const label = displayTimes(`${String(hour).padStart(2,"0")}:00`).match(/\p{Number}+/u)?.[0] || String(hour);
  return label;
}

function lockScreenStrip(model, width) {
  const ctx = new DrawContext();
  ctx.size = new Size(width, 14);
  ctx.opaque = false;
  ctx.respectScreenScale = true;
  // Alpha and patterns survive monochrome tint; all geometry shares the same time scale.
  const insetAt = x => 3.5 - Math.sqrt(Math.max(0, 3.5 ** 2 - (Math.min(x, width - x, 3.5) - 3.5) ** 2));
  for (const segment of model.segments) {
    if (segment.state !== "on" && segment.state !== "off") continue;
    const left = (segment.start - model.start) / 360 * width;
    const right = (segment.end - model.start) / 360 * width;
    ctx.setFillColor(new Color("FFFFFF", segment.state === "on" ? 0.9 : 0.25));
    if (left >= 3.5 && right <= width - 3.5) {
      ctx.fillRect(new Rect(left, 4, right - left, 7));
      continue;
    }
    // Fill each solid span once; adjacent half-point rectangles leave seams on iPhone.
    const xs = [left];
    for (const start of [0, width - 3.5]) {
      for (let i = 0; i <= 12; i++) {
        const x = start + 3.5 * i / 12;
        if (x > left && x < right) xs.push(x);
      }
    }
    xs.push(right);
    const path = new Path();
    path.move(new Point(left, 4 + insetAt(left)));
    for (const x of xs.slice(1)) path.addLine(new Point(x, 4 + insetAt(x)));
    for (const x of xs.slice().reverse()) path.addLine(new Point(x, 11 - insetAt(x)));
    path.closeSubpath();
    ctx.addPath(path);
    ctx.fillPath();
  }
  for (let x = 0; x < width; x += 0.5) {
    const minute = model.start + (x + 0.25) / width * 360;
    const state = model.segments.find(p => p.start <= minute && p.end > minute).state;
    if (state === "on" || state === "off") continue;
    const inset = insetAt(x + 0.25);
    ctx.setFillColor(new Color("FFFFFF", state === "possible" ? 0.8 : 0.35));
    for (let y = 0; y < 7; y++) {
      const top = Math.max(y,inset), bottom = Math.min(y + 1,7 - inset);
      const visible = state === "possible" ? (x + y * 0.5) % 3 < 1 : x % 4 < 1 && y >= 2 && y < 5;
      if (visible && bottom > top) ctx.fillRect(new Rect(x, 4 + top, 0.5, bottom - top));
    }
  }
  const marker = model.marker * width;
  ctx.setFillColor(new Color("FFFFFF"));
  ctx.fillRect(new Rect(marker - 0.75, 1, 1.5, 13));
  ctx.fillEllipse(new Rect(marker - 1.5, 0, 3, 3));
  return ctx.getImage();
}

function addLockScreenSchedule(widget, data, p, checked, ink, now) {
  const model = lockScreenSchedule(data.cells, p.time, nextDayCells(data));
  const clearToday = scheduleView(data.cells, p.slot).clearToday;
  const target = clearToday ? null : lockScreenTarget(data, now);
  const endTime = target?.throughMidnight ? "00:00" : target?.endTime;
  const frame = widget.addStack();
  frame.addSpacer();
  const content = frame.addStack();
  content.layoutVertically();
  // shortcut: 150pt fits the compact accessory; recalibrate if native device evidence shows clipping.
  const width = 150;
  content.size = new Size(width, 0);
  frame.addSpacer();
  const event = content.addStack();
  event.centerAlignContent();
  const iconFrame = event.addStack();
  iconFrame.size = new Size(16, 0);
  const symbol = SFSymbol.named(target ? target.state === "on" ? "bolt" : "bolt.slash" : clearToday ? "bolt" : "questionmark.circle");
  if (symbol) {
    const icon = iconFrame.addImage(symbol.image);
    icon.imageSize = new Size(16, 20);
    icon.tintColor = ink;
    icon.applyFittingContentMode();
  } else addText(iconFrame, target ? target.state === "on" ? "+" : "−" : clearToday ? "+" : "?", 14, ink);
  event.addSpacer(4);
  if (target) {
    addLockScreenTime(event, target.time, ink);
    const separator = event.addStack();
    separator.size = new Size(10, 0);
    addText(separator, " – ", 12, ink);
    addLockScreenTime(event, endTime, ink);
  } else if (clearToday) {
    const message = event.addStack();
    message.layoutVertically();
    addText(message, "Без відключень", 12, ink, true);
    addText(message, "до кінця дня", 9, ink);
    event.addSpacer();
  } else {
    addText(event, "Час невідомий", 12, ink);
  }
  const notices = checked.split(" · ").slice(1);
  if (!symbol && target) notices.unshift(target.state === "on" ? "Заживлення" : "Відключення");
  if (target?.throughMidnight) notices.push("Далі немає даних");
  else if (target && !endTime) notices.push("кінець невідомий");
  event.size = new Size(width, notices.length && !clearToday ? 22 : 26);
  if (notices.length) addText(content, notices.join(" · "), 8, ink);
  content.addSpacer(notices.length ? clearToday ? 1 : 5 : 7);
  const strip = content.addImage(lockScreenStrip(model, width));
  strip.imageSize = new Size(width,14);
  strip.tintColor = ink;
  strip.applyFittingContentMode();
  const axis = content.addStack();
  [model.start, model.start + 180, model.end].forEach((minute,index) => {
    const cell = axis.addStack();
    cell.size = new Size(width / 3, 0);
    if (index) cell.addSpacer();
    addText(cell, lockScreenAxis(minute), 12, ink);
    if (index !== 2) cell.addSpacer();
  });
}

function makeLockScreenWidget(data, group, now, error, family) {
  if (data) data = scheduleQuality(data);
  const widget = new ListWidget();
  const ink = new Color("FFFFFF");
  widget.refreshAfterDate = new Date(nextRefreshAt(error ? null : data, now));
  widget.url = `scriptable:///run?scriptName=${encodeURIComponent(Script.name())}&group=${group}`;
  const p = kyivParts(now);
  const usable = data && data.date === p.date && !error;
  const state = usable && !data.emergency ? data.cells[p.slot] : "unknown";
  const names = {on:"Є світло", off:"Нема світла", possible:"Зараз буде", unknown:"Немає даних"};
  const status = error ? (error.includes("групу") ? "Перевірте групу" : "Немає даних") : !usable ? "Немає графіка" : data.emergency ? "Аварійні відключення" : names[state];
  let detail = error || (!usable ? "Оновіть у Scriptable" : data.emergency ? "Час заживлення невідомий" : "Далі немає даних");
  let nextTime = "";
  if (usable && !data.emergency && state !== "unknown") {
    const next = lockScreenSchedule(data.cells, p.time, nextDayCells(data)).next;
    if (next) {
      nextTime = clock(next.start / 30 % 48) + (next.start >= 1440 ? " завтра" : "");
      detail = `${{on:"Заживлення з", off:"Відключення о", possible:"Можливе заживлення з", unknown:"Немає даних з"}[next.state]} ${nextTime}`;
    } else if (state === "on") detail = "За графіком до кінця доби";
  }
  const checked = usable ? `↻ ${kyivParts(data.checkedAt).time}` : "";
  if (family === "accessoryInline") {
    // Inline accessories accept a single text element; keep all essential meaning in it.
    addText(widget, `${group} · ${status}${nextTime ? ` · зміна ${nextTime}` : ""}`, 12, ink);
    return widget;
  }
  widget.setPadding(2, 3, 2, 3);
  if (family === "accessoryCircular") {
    widget.addAccessoryWidgetBackground = true;
    const shortStatus = state === "possible" && usable && !data.emergency ? "Можливо" : status;
    const line = (text, size, bold = false) => addText(widget, text, size, ink, bold).centerAlignText();
    widget.addSpacer();
    line(shortStatus, 9, true);
    line(nextTime ? nextTime.includes("завтра") ? "Завтра о" : "Зміна о" : "Графік", 8);
    line(nextTime.replace(" завтра", "") || "—", 14, true);
    line(`${group} група`, 8);
    widget.addSpacer();
    return widget;
  }
  if (usable && !data.emergency) {
    // Move 3pt from bottom padding to the pre-strip gap, preserving the time row's position.
    widget.setPadding(2, 3, 7, 3);
    // The six-hour window advances on the hour even when the scheduled state is unchanged.
    widget.refreshAfterDate = new Date(Math.min(widget.refreshAfterDate.getTime(), (Math.floor(now / 3600000) + 1) * 3600000));
    addLockScreenSchedule(widget, data, p, checked, ink, now);
    return widget;
  }
  addText(widget, CITY_NAME, 10, ink);
  addText(widget, status, 13, ink, true);
  addText(widget, detail, 10, ink);
  if (checked) addText(widget, checked, 9, ink);
  return widget;
}

function homeWidgetSize(requestedWidth) {
  let screenWidth = 0;
  try {
    const screen = Device.screenSize();
    screenWidth = Math.min(screen.width, screen.height);
  } catch (_) {}
  // shortcut: standard-screen profiles estimate drawing bounds; calibrate Zoom/large-icon layouts on device.
  const profiles = {320:[292,141],375:[329,155],390:[338,158],393:[338,158],402:[344,162],414:[360,169],428:[364,170],430:[364,170],440:[378,530/3]};
  const known = profiles[screenWidth];
  const fallbackWidth = screenWidth > 0 ? Math.min(378, Math.max(240, screenWidth - 64)) : 378;
  const size = known || [fallbackWidth, Math.min(530/3, (fallbackWidth - 16) / 2)];
  // Old installers sent 378 on every phone. Treat that value as automatic sizing.
  const custom = Number.isFinite(requestedWidth) && requestedWidth >= 300 && requestedWidth <= 500 && requestedWidth !== 378;
  const width = custom ? (screenWidth > 0 ? Math.min(requestedWidth, size[0]) : requestedWidth) : size[0];
  return {width, height:custom && !screenWidth ? (Math.abs(width - 378) < 2 ? 530/3 : 170) : size[1]};
}

function makeWidget(data, group, now, error = "", settings = {}) {
  if (["accessoryRectangular", "accessoryInline", "accessoryCircular"].includes(config.widgetFamily)) {
    return makeLockScreenWidget(data, group, now, error, config.widgetFamily);
  }
  if (data) data = scheduleQuality(data);
  const host = new ListWidget();
  const widget = host.addStack();
  widget.layoutVertically();
  const dimensions = homeWidgetSize(settings.widgetWidth);
  const small = config.widgetFamily === "small";
  const surfaceHeight = dimensions.height;
  const surfaceWidth = small ? surfaceHeight : dimensions.width;
  widget.size = new Size(0, surfaceHeight);
  const compact = surfaceWidth < 350;
  const verticalInset = compact ? 4 : 0;
  const timeGap = compact ? 4 : 8;
  host.setPadding(0, 0, 0, 0);
  const ink = themeColor("181B23", "F6F7FB");
  const muted = themeColor(GLASS_STYLE ? "525E70" : "5D6370", "B5BDCD");
  const amber = themeColor("916214", "CFB879");
  const red = themeColor("A95E64", "DC8587");
  const green = themeColor("487E64", "72C69B");
  const gradient = new LinearGradient();
  gradient.colors = GLASS_STYLE
    ? [themeColor("F5F8FC", "202F38"), themeColor("E8EEF5", "111925"), themeColor("E1E8F1", "0B121C"), themeColor("DCE4EE", "202D40")]
    : [themeColor("FFFFFF", "202020"), themeColor("F6F6F6", "161616"), themeColor("F0F0F0", "0B0B0B")];
  gradient.locations = GLASS_STYLE ? [0, 0.3, 0.65, 1] : [0, 0.5, 1];
  gradient.startPoint = new Point(GLASS_STYLE ? 0 : 0.5, 0);
  gradient.endPoint = new Point(GLASS_STYLE ? 1 : 0.5, 1);
  host.backgroundGradient = gradient;
  if (GLASS_STYLE) {
    widget.cornerRadius = 26;
    widget.backgroundImage = glassReflections(surfaceWidth, surfaceHeight);
  }
  host.refreshAfterDate = new Date(nextRefreshAt(error ? null : data, now));
  host.url = `scriptable:///run?scriptName=${encodeURIComponent(Script.name())}&group=${group}`;
  const p = kyivParts(now);
  const usable = data && data.date === p.date && !error;
  const nextCells = usable && !data.emergency ? nextDayCells(data) : null;
  const view = usable && !data.emergency ? eventView(data.cells, p.slot, nextCells) : null;
  const showTomorrow = view && !small && nextCells;
  if (view && !small && !nextCells) {
    const nextHour = (Math.floor(now / 3600000) + 1) * 3600000;
    host.refreshAfterDate = new Date(Math.min(host.refreshAfterDate.getTime(), nextHour));
  }
  const statusColor = view?.state === "on" ? green : view?.state === "off" ? red : amber;
  if (small && view) {
    widget.setPadding(0, 0, 0, 0);
    const dial = widget.addStack();
    dial.size = new Size(surfaceWidth, surfaceHeight);
    dial.backgroundImage = scheduleDial(data.cells, dial.size);
    const content = addDialContent(dial, p.time);
    const textWidth = Math.min(surfaceWidth - 38, content.size.width);
    const inset = (content.size.width - textWidth) / 2;
    content.setPadding(0, inset, 0, inset);
    content.addSpacer();

    const status = content.addStack();
    status.addSpacer();
    addPowerBadge(status, view.state, statusColor, true);
    status.addSpacer();
    content.addSpacer(2);
    const headline = view.headline.replace(/^Наступне відключення/, "Наступне").replace(/^Відключення триває/, "Ще триває");
    addCenteredText(content, headline, 13, muted).minimumScaleFactor = 0.65;
    content.addSpacer(3);

    const hasRange = /^\d{2}:\d{2}$/.test(view.detail);
    const value = hasRange ? `${view.value}–${view.detail}` : view.value;
    const displayLength = displayTimes(value).length;
    let fontSize = hasRange ? 24 : 18;
    if (hasRange && (displayLength > value.length || textWidth < 80)) {
      // shortcut: estimate range width at 0.52 em per character, recalibrate if a device clips.
      fontSize = Math.min(18, Math.floor(textWidth / (displayLength * 0.52)));
    }
    addCenteredText(content, value, fontSize, ink, true).minimumScaleFactor = 0.55;
    content.addSpacer(2);
    addCenteredText(content, `${CITY_NAME} · ${group}`, 13, muted);
    content.addSpacer(2);
    const checked = content.addStack();
    checked.addSpacer();
    addCheckedTime(checked, data.checkedAt, muted);
    checked.addSpacer();
    content.addSpacer();
    return host;
  }
  const clearMessage = view && view.clearToday && !/^\d{2}:\d{2}$/.test(view.value);
  if (small) widget.setPadding(12, 13, 12, 13);
  else if (showTomorrow) widget.setPadding(compact ? 7 : 12, 16, compact ? 7 : 12, 16);
  else widget.setPadding((clearMessage ? 16 : 12) - verticalInset, 16, 16 - verticalInset, 16);
  const header = widget.addStack();
  header.topAlignContent();
  addText(header, small ? `${CITY_NAME} · ${group}` : CITY_NAME, small ? 12 : 14, ink, true);
  header.addSpacer();
  if (view) addPowerBadge(header, view.state, statusColor);
  else if (!small) addText(header, p.date.slice(8) + "." + p.date.slice(5, 7), 11, muted);
  if (!small) {
    const metadata = widget.addStack();
    metadata.centerAlignContent();
    addText(metadata, `${group} група`, 10, muted);
    metadata.addSpacer();
    if (view) addCheckedTime(metadata, data.checkedAt, muted);
    widget.addSpacer(showTomorrow ? 2 : clearMessage ? 8 : 2);
  }
  if (view && (!clearMessage || showTomorrow)) widget.addSpacer();
  if (!usable) {
    widget.addSpacer();
    const message = addText(widget, error || "Немає графіка на сьогодні", small ? 16 : 19, ink, true);
    if (small) message.lineLimit = 2;
    widget.addSpacer(5);
    const retry = addText(widget, "Торкніться, щоб перевірити ще раз", 11, muted);
    if (small) retry.lineLimit = 2;
    widget.addSpacer();
    if (!small) addText(widget, data ? `Останні дані: ${data.date}` : "Успішного оновлення ще не було", 11, muted);
    return host;
  }
  const notices = [];
  if (data.emergency) {
    widget.addSpacer();
    const message = addText(widget, "Аварійні відключення", small ? 16 : 20, red, true);
    if (small) message.lineLimit = 2;
    widget.addSpacer(5);
    const detail = addText(widget, "Час заживлення невідомий", small ? 11 : 12, muted);
    if (small) detail.lineLimit = 2;
    widget.addSpacer();
  } else {
    const title = widget.addStack();
    title.addSpacer();
    addText(title, view.headline, 11, muted);
    title.addSpacer();
    widget.addSpacer(clearMessage ? 4 : 2);
    const main = widget.addStack();
    main.centerAlignContent();
    main.addSpacer();
    const timeSize = showTomorrow ? compact ? 24 : 30 : notices.length ? 29 : 36;
    addText(main, view.value, /^\d{2}:\d{2}$/.test(view.value) ? timeSize : clearMessage && !showTomorrow ? 26 : 22, ink, true);
    if (/^\d{2}:\d{2}$/.test(view.detail)) {
      main.addSpacer(timeGap);
      addText(main, "—", 22, muted);
      main.addSpacer(timeGap);
      addText(main, view.detail, timeSize, ink, true);
    }
    main.addSpacer();
    const subtitle = view.following || (/^\d{2}:\d{2}$/.test(view.detail) ? "" : view.detail);
    if (subtitle && !showTomorrow) {
      widget.addSpacer(3);
      const following = widget.addStack();
      following.addSpacer();
      addText(following, subtitle, 10, muted);
      following.addSpacer();
    }
    const chartGap = 2;
    if (showTomorrow) widget.addSpacer(1);
    else {
      widget.addSpacer(notices.length ? Math.max(2, Math.round(chartGap / 2)) : chartGap);
      widget.addSpacer();
    }
  }
  if (notices.length) addText(widget, notices.join(" · "), 10, amber).lineLimit = 2;
  if (!view && !small) addCheckedTime(widget, data.checkedAt, muted);
  if (view) {
    if (!showTomorrow) widget.addSpacer(4);
    if (showTomorrow) addText(widget, "Сьогодні", 9, muted);
    const graphic = showTomorrow ? timeline(data.cells) : timelineGraphic(data.cells, p.time);
    const displayWidth = surfaceWidth - 32;
    const addChartFrame = image => {
      const frame = widget.addStack();
      frame.size = new Size(displayWidth, displayWidth * image.size.height / image.size.width);
      frame.setPadding(0, 0, 0, 0);
      frame.backgroundImage = image;
      return frame;
    };
    // Match both native frames so Scriptable scales the bars the same way.
    const chart = addChartFrame(graphic);
    // Tint stays dynamic after rendering; DrawContext would freeze the marker color.
    const marker = chart.addImage(timelineMarker(graphic, p.time, showTomorrow ? 0 : undefined));
    marker.resizable = true;
    marker.imageSize = chart.size;
    marker.tintColor = themeColor("000000", "F6F7FB");
    marker.applyFittingContentMode();
    if (showTomorrow) {
      addText(widget, "Завтра", 9, muted);
      addChartFrame(timeline(nextCells)).addSpacer(displayWidth);
      addChartFrame(timelineRuler()).addSpacer(displayWidth);
    }
    const ticks = widget.addStack();
    ticks.size = new Size(displayWidth, 0);
    ticks.setPadding(0, 0, 0, 0);
    const axisFont = 12;
    ["00:00", "03:00", "06:00", "09:00", "12:00", "15:00", "18:00", "21:00", "24:00"].forEach((time, i) => {
      if (i) ticks.addSpacer();
      let label = showTomorrow ? time.slice(0, 2) : displayTimes(time).replace(/[:.][0٠۰]{2}(?![0-9٠-٩۰-۹])/u, "");
      if (i === 8 && /^\p{Number}+$/u.test(label)) label = "24";
      label = label.match(/\p{Number}+/u)?.[0] || label;
      addText(ticks, label, axisFont, muted);
    });
  } else widget.addSpacer();
  return host;
}

async function offerNotificationTest() {
  const fm = FileManager.local();
  const marker = fm.joinPath(fm.documentsDirectory(), "chernivtsi-notification-test-v1.txt");
  if (fm.fileExists(marker)) return;
  const prompt = new Alert();
  prompt.title = "Сповіщення про зміни графіка";
  prompt.message = "Щоб перевірити доставку, дозволь сповіщення, якщо iOS запитає, і заблокуй iPhone. Тестове повідомлення має з’явитися через хвилину.";
  prompt.addAction("Перевірити сповіщення");
  prompt.addCancelAction("Пропустити");
  if (await prompt.presentAlert() === 0) {
    const test = new Notification();
    test.title = "⚡ Тестове сповіщення";
    test.body = `Сповіщення від віджета «${APP_NAME}» доставлено.`;
    test.sound = "default";
    test.setTriggerDate(new Date(Date.now() + 60000));
    try {
      await test.schedule();
    } catch (error) {
      console.log(`Notification test: ${error.message}`);
      const help = new Alert();
      help.title = "Не вдалося запланувати сповіщення";
      help.message = "Перевір дозвіл у Параметри → Сповіщення → Scriptable та ввімкни показ на замкненому екрані. Запусти скрипт знову, щоб повторити тест.";
      help.addAction("Гаразд");
      await help.presentAlert();
      return;
    }
  }
  fm.writeString(marker, "1");
}

async function buildWidget(settings = {}) {
  if (config.runsInApp) {
    try { await offerNotificationTest(); }
    catch (error) { console.log(`Notification setup: ${error.message}`); }
  }
  const rawGroup = args.widgetParameter || (args.queryParameters && args.queryParameters.group) || settings.group || DEFAULT_GROUP;
  const group = Number(rawGroup);
  const now = Date.now();
  let data = null, error = "";
  if (!Number.isInteger(group) || group < 1 || group > 12) error = "Вкажіть групу від 1 до 12";
  else {
    try { data = await getSchedule(group, now); }
    catch (e) { console.log(e.message); error = "Не вдалося прочитати дані"; }
  }
  const widget = makeWidget(data, Number.isInteger(group) ? group : "?", Date.now(), error, settings);
  widget.refreshAfterDate = new Date(Math.min(widget.refreshAfterDate.getTime(), now + 30 * 60000));
  await notifyScheduleChange(data, group, now);
  return widget;
}

module.exports = {apiVersion: 1, build: buildWidget};
