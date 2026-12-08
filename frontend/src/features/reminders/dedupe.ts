const KEY_PREFIX = 'genie.reminders.shown.v1';
const MAX_AGE_MS = 7 * 24 * 60 * 60 * 1000;

type ShownMap = Record<string, number>;

function storageKey(userId: string): string {
  return `${KEY_PREFIX}.${userId}`;
}

function read(userId: string): ShownMap {
  try {
    const raw = localStorage.getItem(storageKey(userId));
    if (!raw) return {};
    const parsed = JSON.parse(raw) as unknown;
    if (!parsed || typeof parsed !== 'object') return {};
    return parsed as ShownMap;
  } catch {
    return {};
  }
}

function write(userId: string, map: ShownMap): void {
  try {
    localStorage.setItem(storageKey(userId), JSON.stringify(map));
  } catch {
    // localStorage 不可用时只做同页去重。
  }
}

export function hasBeenShown(userId: string, deliveryId: string): boolean {
  return Boolean(read(userId)[deliveryId]);
}

export function markShown(userId: string, deliveryId: string): void {
  const now = Date.now();
  const map = read(userId);
  const pruned: ShownMap = {};
  for (const [id, time] of Object.entries(map)) {
    if (typeof time === 'number' && now - time < MAX_AGE_MS) pruned[id] = time;
  }
  pruned[deliveryId] = now;
  write(userId, pruned);
}
