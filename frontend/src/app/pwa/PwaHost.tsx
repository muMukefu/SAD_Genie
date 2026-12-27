import { useEffect, useRef, useState, useSyncExternalStore } from 'react';
import styles from './PwaHost.module.css';
import { consumePrompt, getPrompt, subscribePrompt } from './installPrompt';

const DISMISS_KEY = 'yijitong:pwa-install-dismissed-at';
const DISMISS_MS = 14 * 24 * 60 * 60 * 1000;

function isStandalone(): boolean {
  return (typeof window.matchMedia === 'function'
      && window.matchMedia('(display-mode: standalone)').matches)
    || (window.navigator as Navigator & { standalone?: boolean }).standalone === true;
}

function isIosSafari(): boolean {
  const ua = window.navigator.userAgent;
  return /iPad|iPhone|iPod/.test(ua)
    && /Safari/.test(ua)
    && !/CriOS|FxiOS|EdgiOS|MicroMessenger|QQ|WeChat|FBAN|FBAV|Instagram/.test(ua);
}

function recentlyDismissed(): boolean {
  try {
    const at = Number(window.localStorage.getItem(DISMISS_KEY) ?? 0);
    return Number.isFinite(at) && Date.now() - at < DISMISS_MS;
  } catch {
    return false;
  }
}

export function PwaHost() {
  const installEvent = useSyncExternalStore(subscribePrompt, getPrompt);
  const installVisible = !!installEvent && !isStandalone() && !recentlyDismissed();
  const [iosHint, setIosHint] = useState(false);
  const [updateReady, setUpdateReady] = useState(false);
  const [offline, setOffline] = useState(() =>
    typeof window.navigator.onLine === 'boolean' ? !window.navigator.onLine : false);
  const reloadForUpdate = useRef(false);

  useEffect(() => {
    if (isStandalone()) return;
    if (isIosSafari() && !recentlyDismissed()) setIosHint(true);
    const onInstalled = () => setIosHint(false);
    window.addEventListener('appinstalled', onInstalled);
    return () => window.removeEventListener('appinstalled', onInstalled);
  }, []);

  useEffect(() => {
    const onUpdate = () => setUpdateReady(true);
    const onOnline = () => setOffline(false);
    const onOffline = () => setOffline(true);
    window.addEventListener('pwa:update-ready', onUpdate);
    window.addEventListener('online', onOnline);
    window.addEventListener('offline', onOffline);
    return () => {
      window.removeEventListener('pwa:update-ready', onUpdate);
      window.removeEventListener('online', onOnline);
      window.removeEventListener('offline', onOffline);
    };
  }, []);

  useEffect(() => {
    if (!('serviceWorker' in navigator)) return;
    let refreshing = false;
    const onChange = () => {
      if (!reloadForUpdate.current || refreshing) return;
      refreshing = true;
      window.location.reload();
    };
    navigator.serviceWorker.addEventListener('controllerchange', onChange);
    return () => navigator.serviceWorker.removeEventListener('controllerchange', onChange);
  }, []);

  async function install() {
    const event = consumePrompt();
    if (!event) return;
    try {
      await event.prompt();
      if ((await event.userChoice).outcome === 'dismissed') dismissInstall();
    } catch {
      // 安装事件只能使用一次，等待浏览器下次提供。
    }
  }

  async function applyUpdate() {
    const registration = await navigator.serviceWorker.getRegistration();
    if (registration?.waiting) {
      reloadForUpdate.current = true;
      registration.waiting.postMessage({ type: 'SKIP_WAITING' });
      return;
    }
    window.location.reload();
  }

  function dismissInstall() {
    try {
      window.localStorage.setItem(DISMISS_KEY, String(Date.now()));
    } catch {
      // 隐私模式下 localStorage 可能不可用，忽略即可。
    }
    consumePrompt();
    setIosHint(false);
  }

  if (!offline && !updateReady && !installVisible && !iosHint) return null;

  return (
    <div className={styles.host} aria-live="polite">
      {offline ? (
        <div className={styles.card} role="status">
          <div>
            <strong>当前离线</strong>
            <p className={styles.text}>网络不可用，部分功能暂时无法使用。</p>
          </div>
        </div>
      ) : null}

      {updateReady ? (
        <div className={styles.card} role="status">
          <div>
            <strong>新版本已就绪</strong>
            <p className={styles.text}>刷新后即可使用最新版本。</p>
          </div>
          <div className={styles.actions}>
            <button type="button" className={styles.primary} onClick={() => void applyUpdate()}>立即更新</button>
            <button type="button" className={styles.ghost} onClick={() => setUpdateReady(false)}>稍后</button>
          </div>
        </div>
      ) : installVisible ? (
        <div className={styles.card} role="status">
          <div>
            <strong>安装“一济通”到桌面</strong>
            <p className={styles.text}>全屏打开，像 App 一样使用课表、待办和交流区。</p>
          </div>
          <div className={styles.actions}>
            <button type="button" className={styles.primary} onClick={() => void install()}>安装</button>
            <button type="button" className={styles.ghost} onClick={dismissInstall}>暂不</button>
          </div>
        </div>
      ) : iosHint ? (
        <div className={styles.card} role="status">
          <div>
            <strong>在 iPhone 上安装</strong>
            <p className={styles.text}>用 Safari 打开，点“分享” → “添加到主屏幕”。</p>
          </div>
          <div className={styles.actions}>
            <button type="button" className={styles.ghost} onClick={dismissInstall}>知道了</button>
          </div>
        </div>
      ) : null}
    </div>
  );
}
