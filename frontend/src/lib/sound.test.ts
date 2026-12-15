import { beforeEach, describe, expect, it } from 'vitest';
import {
  isSoundEnabled,
  playBingoSound,
  playMarkSound,
  playSessionEventSound,
  playTileTakenSound,
  playTimeWarningSound,
  playUnmarkSound,
  setSoundEnabled,
  unlockAudio,
} from './sound';

describe('sound', () => {
  beforeEach(() => {
    window.localStorage.clear();
  });

  it('defaults to enabled and persists sound preference', () => {
    expect(isSoundEnabled()).toBe(true);

    setSoundEnabled(false);
    expect(isSoundEnabled()).toBe(false);

    setSoundEnabled(true);
    expect(isSoundEnabled()).toBe(true);
  });

  it('safely executes all sound functions when Web Audio API is unavailable', () => {
    expect(() => {
      unlockAudio();
      playMarkSound();
      playUnmarkSound();
      playTileTakenSound('Classic');
      playTileTakenSound('Lockout');
      playTileTakenSound('Coop');
      playTileTakenSound('Blitz');
      playBingoSound(false);
      playBingoSound(true);
      playTimeWarningSound(false);
      playTimeWarningSound(true);
      playSessionEventSound('opened');
      playSessionEventSound('closed');
    }).not.toThrow();
  });
});
