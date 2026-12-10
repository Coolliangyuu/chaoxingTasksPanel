(() => {
  const text = element => (element?.textContent ?? '').replace(/\s+/g, ' ').trim();
  const visible = element => element && element.getClientRects().length > 0;
  const normalize = value => value.normalize('NFKC').toLowerCase().replace(/[\s_-]+/g, ' ').trim();
  const states = [
    ['overdue', /(?:已截止|已过期|已结束).*(?:未提交|未交)|^(?:overdue|expired|closed)\s*[,·:]?\s*(?:not (?:submitted|turned in)|uncommitted)$/],
    ['redo', /待重做|打回|退回|重做|待订正|待补交|^(?:redo(?: required)?|returned|needs revision|resubmit|to be redone)$/],
    ['draft', /草稿|^(?:draft|saved draft)$/],
    ['pending', /未提交|未交|未完成|未作答|未做|未答|待提交|待完成|待作答|^(?:uncommitted|unsubmitted|not (?:yet )?(?:submitted|committed|completed|started|answered|turned in)|to be (?:submitted|completed|answered)|pending(?: submission)?|incomplete)$/],
    ['review', /待批阅|待批改|待评阅|待评分|^(?:to be (?:marked|graded|reviewed|evaluated)|(?:awaiting|pending) (?:review|grading|marking)|not (?:yet )?(?:marked|graded|reviewed))$/],
    ['graded', /已批阅|已批改|已评阅|已阅|已评分|^(?:marked|graded|reviewed|evaluated)$/],
    ['completed', /已完成|已作答|已做|已答|^(?:complete|completed|finished|answered)$/],
    ['submitted', /已提交|已交|^(?:submitted|committed|turned in)$/]
  ];
  const classify = status => states.find(([, pattern]) => pattern.test(normalize(status)))?.[0] ?? 'unknown';
  const categoryOf = state => ['overdue', 'pending', 'draft', 'redo'].includes(state) ? 'pending' :
    state === 'unknown' ? 'unknown' : 'done';
  const relativeTime = /\b(?:remaining|left|closes in|due in)\b|剩余|还剩|后截止/i;
  const closedTime = /已截止|已结束|已过期|\b(?:overdue|expired|closed|past due|deadline (?:has )?passed)\b/i;
  const timingLabel = new RegExp(relativeTime.source + '|' + closedTime.source +
    '|截止|到期|未开始|\\b(?:due|deadline|end time|not started)\\b', 'i');
  const clock = Date.now();
  function parseTime(label) {
    const normalized = normalize(label);
    const result = { Deadline: null, Estimated: false, Timing: label || null, Closed: closedTime.test(normalized) };
    const fullDate = [...label.matchAll(/(\d{4})[-/.年](\d{1,2})[-/.月](\d{1,2})日?[T\s]+(\d{1,2})[:：](\d{2})(?:[:：](\d{2}))?(?:\s*(AM|PM))?/gi)];
    if (fullDate.length && (fullDate.length > 1 || !/开始|发布|\b(?:start(?:s|ed)?|publish(?:ed)?)\b/i.test(label) ||
        /截止|到期|\b(?:due|deadline|end(?:s)?)\b/i.test(label))) {
      const [, y, m, d, h, mm, ss = '0', meridiem] = fullDate.at(-1);
      const [year, month, day, rawHour, min, sec] = [y, m, d, h, mm, ss].map(Number);
      const hour = meridiem ? rawHour % 12 + (meridiem.toUpperCase() === 'PM' ? 12 : 0) : rawHour;
      if (year >= 2000 && year <= 2100 && month >= 1 && month <= 12 && day >= 1 && day <= 31 &&
          min <= 59 && sec <= 59 && (meridiem ? rawHour >= 1 && rawHour <= 12 : rawHour <= 23)) {
        const wallTime = new Date(Date.UTC(year, month - 1, day, hour, min, sec));
        if (wallTime.getUTCDate() === day) result.Deadline = new Date(+wallTime - 8 * 3600000).toISOString();
      }
    } else if (!result.Closed && relativeTime.test(normalized)) {
      let seconds = 0;
      for (const [, number, unit] of normalized.matchAll(/(\d+)\s*(小时|分钟|天|分|秒|days?|hours?|hrs?|minutes?|mins?|seconds?|secs?|[dhms])(?![a-z])/g)) {
        const scale = ({ 天: 86400, 小时: 3600, 分钟: 60, 分: 60, 秒: 1 })[unit] ??
          ({ d: 86400, h: 3600, m: 60, s: 1 })[unit[0]];
        seconds += Number(number) * scale;
      }
      if (seconds > 0 && seconds < 3153600000) {
        result.Deadline = new Date(clock + seconds * 1000).toISOString();
        result.Estimated = true;
      }
    }
    return result;
  }
  const base = location.protocol === 'https:' ? location.href : 'https://mooc1-api.chaoxing.com/';
  const safeLink = raw => {
    if (!raw) return null;
    try {
      const url = new URL(raw, base);
      const isAssignmentLink = /\/work(?:\/|$)/.test(url.pathname) ||
        (url.hostname === 'mooc1-api.chaoxing.com' &&
         url.pathname === '/mooc-ans/android/mtaskmsgspecial' &&
         url.searchParams.has('taskrefId') && url.searchParams.has('enc_task'));
      if (isAssignmentLink && url.protocol === 'https:' &&
          (url.hostname === 'chaoxing.com' || url.hostname.endsWith('.chaoxing.com'))) return url.href;
    } catch {}
    return null;
  };
  const rows = new Map();
  const selectors = 'ul.nav > li, li[onclick*="goTask"], li[data*="/work/"], tr[data*="/work/"], [data-workid]';
  const candidates = [...document.querySelectorAll(selectors)].filter(visible);
  for (const row of candidates) {
    const option = row.querySelector('[role="option"]') || row;
    const known = row.querySelector('[role="option"]');
    const titleNode = option.querySelector('.work-title, .workTitle, .task-title, .taskName, p, h3, h4');
    const title = text(titleNode) || (titleNode?.getAttribute('title') ?? '').trim();
    if (!title) continue;
    const labels = [...option.querySelectorAll('span')].map(text).filter(Boolean);
    const status = text(option.querySelector('.work-status, .workStatus, .taskStatus, span.status')) ||
      labels.find(label => label.length <= 48 && classify(label) !== 'unknown') ||
      (known ? labels[0] : '') || '';
    const course = text(option.querySelector('.course-name, .courseName, .work-course, .course')) ||
      (known ? labels[1] : '') || '—';
    const timing = text(option.querySelector('.fr, .endTime, .deadline, .leftTime, .work-time')) ||
      labels.find(label => timingLabel.test(label)) || '';
    const raw = row.getAttribute('data') || row.getAttribute('data-href') || option.querySelector('a[href*="/work/"]')?.getAttribute('href');
    const url = safeLink(raw);
    if (!known && !url && classify(status) === 'unknown') continue;
    const key = raw || title + '\n' + course + '\n' + status;
    const state = classify(status);
    rows.set(key, { Title: title, Course: course, Status: status, State: state, Category: categoryOf(state), Url: url, ...parseTime(timing) });
  }
  const whole = document.body?.innerText ?? '';
  const partial = [...document.querySelectorAll('a, button')].some(element =>
    visible(element) && /^(下一页|加载更多|查看更多|下页|next(?: page)?|load more|see more|view more)$/i.test(text(element)) &&
    !element.disabled && element.getAttribute('aria-disabled') !== 'true' && !element.closest('.disabled'));
  if (document.querySelector('input[type="password"]') && /登录|\b(?:sign in|log in|login)\b/i.test(whole)) return { Kind: 'login', Rows: [], Partial: false };
  if (/安全验证|访问频繁|人机验证|请完成验证|请进行验证|请求过于频繁|\b(?:security verification|verify you are human|too many requests)\b/i.test(whole.slice(0, 800))) return { Kind: 'verification', Rows: [], Partial: false };
  if (rows.size) return { Kind: 'ready', Rows: [...rows.values()], Partial: partial || rows.size < candidates.length };
  if (/暂无(?:任何|相关)?作业|没有(?:任何|相关)?作业|未发布作业|暂无数据|暂无任务|\bno (?:assignments?|homework|tasks?|data)(?: available| found)?\b/i.test(whole) && candidates.length === 0)
    return { Kind: 'empty', Rows: [], Partial: false };
  return { Kind: 'unknown', Rows: [], Partial: false };
})()
