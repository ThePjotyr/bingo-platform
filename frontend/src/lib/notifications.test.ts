import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  isDesktopNotificationEnabled,
  isDesktopNotificationSupported,
  requestDesktopNotificationAccess,
  sendDesktopNotification,
  setDesktopNotificationEnabled,
} from './notifications';

describe('notifications', () => {
  const originalNotification = globalThis.Notification;

  beforeEach(() => {
    window.localStorage.clear();
  });

  afterEach(() => {
    Object.defineProperty(globalThis, 'Notification', {
      value: originalNotification,
      configurable: true,
      writable: true,
    });
    vi.restoreAllMocks();
  });

  it('safely handles unsupported Notification API', async () => {
    Object.defineProperty(globalThis, 'Notification', {
      value: undefined,
      configurable: true,
      writable: true,
    });

    expect(isDesktopNotificationSupported()).toBe(false);
    expect(isDesktopNotificationEnabled()).toBe(false);
    expect(await requestDesktopNotificationAccess()).toBe(false);
    expect(sendDesktopNotification('Title', 'Body')).toBe(false);
  });

  it('gates notifications to backgrounded tabs unless forced', () => {
    const created: { title: string; body: string | undefined; tag: string | undefined }[] = [];

    class MockNotification {
      static permission: NotificationPermission = 'granted';
      static requestPermission = vi.fn(async () => 'granted' as NotificationPermission);
      onclick: (() => void) | null = null;
      close = vi.fn();

      constructor(title: string, opts?: NotificationOptions) {
        created.push({ title, body: opts?.body, tag: opts?.tag });
      }
    }

    Object.defineProperty(globalThis, 'Notification', {
      value: MockNotification,
      configurable: true,
      writable: true,
    });

    setDesktopNotificationEnabled(true);
    expect(isDesktopNotificationEnabled()).toBe(true);

    // Focused/visible tab -> suppressed unless force: true
    vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('visible');
    vi.spyOn(document, 'hasFocus').mockReturnValue(true);
    expect(sendDesktopNotification('Suppressed', 'Should not fire')).toBe(false);
    expect(created).toHaveLength(0);

    // Forced notification -> fires even when focused
    expect(sendDesktopNotification('Forced', 'Test alert', { tag: 'test', force: true })).toBe(true);
    expect(created).toHaveLength(1);
    expect(created[0]).toEqual({ title: 'Forced', body: 'Test alert', tag: 'test' });

    // Backgrounded tab -> fires without force
    vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('hidden');
    expect(sendDesktopNotification('Background', 'New mark', { tag: 'mark-1' })).toBe(true);
    expect(created).toHaveLength(2);
  });
});
