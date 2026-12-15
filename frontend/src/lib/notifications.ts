const NOTIF_STORAGE_KEY = 'bingo:desktopNotificationsEnabled';

export function isDesktopNotificationSupported(): boolean {
  return typeof window !== 'undefined' && typeof Notification !== 'undefined';
}

export function getDesktopNotificationPermission(): NotificationPermission | 'unsupported' {
  if (!isDesktopNotificationSupported()) return 'unsupported';
  return Notification.permission;
}

export function isDesktopNotificationEnabled(): boolean {
  if (!isDesktopNotificationSupported()) return false;
  if (Notification.permission !== 'granted') return false;
  try {
    return window.localStorage.getItem(NOTIF_STORAGE_KEY) === 'true';
  } catch {
    return false;
  }
}

export function setDesktopNotificationEnabled(enabled: boolean): void {
  try {
    window.localStorage.setItem(NOTIF_STORAGE_KEY, enabled ? 'true' : 'false');
  } catch {
    // ignore storage errors
  }
}

export async function requestDesktopNotificationAccess(): Promise<boolean> {
  if (!isDesktopNotificationSupported()) return false;
  if (Notification.permission === 'granted') {
    setDesktopNotificationEnabled(true);
    return true;
  }
  if (Notification.permission === 'denied') {
    return false;
  }
  try {
    const permission = await Notification.requestPermission();
    const granted = permission === 'granted';
    setDesktopNotificationEnabled(granted);
    return granted;
  } catch {
    return false;
  }
}

export function sendDesktopNotification(
  title: string,
  body: string,
  options?: { tag?: string; force?: boolean },
): boolean {
  if (!isDesktopNotificationEnabled()) return false;

  const isBackgrounded =
    typeof document !== 'undefined' &&
    (document.visibilityState === 'hidden' || (typeof document.hasFocus === 'function' && !document.hasFocus()));

  if (!options?.force && !isBackgrounded) {
    return false;
  }

  try {
    const notif = new Notification(title, {
      body,
      ...(options?.tag ? { tag: options.tag } : {}),
    });
    notif.onclick = () => {
      if (typeof window !== 'undefined') {
        window.focus();
      }
      notif.close();
    };
    return true;
  } catch {
    return false;
  }
}
