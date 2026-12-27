type InstallPrompt = Event & {
  prompt: () => Promise<void>;
  userChoice: Promise<{ outcome: 'accepted' | 'dismissed' }>;
};

// 浏览器可能在登录页就发出安装事件。跨路由保存，提示仍只在应用内展示。
let pending: InstallPrompt | null = null;
const listeners = new Set<() => void>();

function publish(event: InstallPrompt | null) {
  pending = event;
  listeners.forEach(notify => notify());
}

export function getPrompt() {
  return pending;
}

export function subscribePrompt(notify: () => void) {
  listeners.add(notify);
  return () => { listeners.delete(notify); };
}

export function consumePrompt() {
  const event = pending;
  if (event) publish(null);
  return event;
}

export function listenForInstall() {
  const capture = (event: Event) => {
    event.preventDefault();
    publish(event as InstallPrompt);
  };
  window.addEventListener('beforeinstallprompt', capture);
  window.addEventListener('appinstalled', consumePrompt);
  return () => {
    window.removeEventListener('beforeinstallprompt', capture);
    window.removeEventListener('appinstalled', consumePrompt);
    consumePrompt();
  };
}
