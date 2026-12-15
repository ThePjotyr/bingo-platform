import type { RoomMode } from '../api/types';

const SOUND_STORAGE_KEY = 'bingo:soundEnabled';

interface WindowWithWebkitAudio {
  AudioContext?: typeof AudioContext;
  webkitAudioContext?: typeof AudioContext;
}

let audioCtx: AudioContext | null = null;

function getAudioContext(): AudioContext | null {
  if (typeof window === 'undefined') return null;
  if (audioCtx) {
    if (audioCtx.state === 'suspended') {
      void audioCtx.resume().catch(() => {});
    }
    return audioCtx;
  }

  const win = window as unknown as WindowWithWebkitAudio;
  const Ctor = win.AudioContext ?? win.webkitAudioContext;
  if (!Ctor) return null;

  try {
    audioCtx = new Ctor();
    if (audioCtx.state === 'suspended') {
      void audioCtx.resume().catch(() => {});
    }
    return audioCtx;
  } catch {
    return null;
  }
}

export function isSoundEnabled(): boolean {
  try {
    const raw = window.localStorage.getItem(SOUND_STORAGE_KEY);
    if (raw === null) return true;
    return raw !== 'false';
  } catch {
    return true;
  }
}

export function setSoundEnabled(enabled: boolean): void {
  try {
    window.localStorage.setItem(SOUND_STORAGE_KEY, enabled ? 'true' : 'false');
  } catch {
    // ignore storage errors in restricted contexts
  }
}

export function unlockAudio(): void {
  if (!isSoundEnabled()) return;
  const ctx = getAudioContext();
  if (ctx && ctx.state === 'suspended') {
    void ctx.resume().catch(() => {});
  }
}

interface ToneOptions {
  freq: number;
  freqEnd?: number;
  duration: number;
  delay?: number;
  type?: OscillatorType;
  gain?: number;
}

function playTone(ctx: AudioContext, opts: ToneOptions): void {
  const startTime = ctx.currentTime + (opts.delay ?? 0);
  const osc = ctx.createOscillator();
  const gainNode = ctx.createGain();

  osc.type = opts.type ?? 'sine';
  osc.frequency.setValueAtTime(opts.freq, startTime);
  if (opts.freqEnd !== undefined) {
    osc.frequency.exponentialRampToValueAtTime(Math.max(20, opts.freqEnd), startTime + opts.duration);
  }

  const peak = opts.gain ?? 0.12;
  gainNode.gain.setValueAtTime(0.0001, startTime);
  gainNode.gain.exponentialRampToValueAtTime(peak, startTime + 0.012);
  gainNode.gain.exponentialRampToValueAtTime(0.0001, startTime + opts.duration);

  osc.connect(gainNode);
  gainNode.connect(ctx.destination);

  osc.start(startTime);
  osc.stop(startTime + opts.duration + 0.02);
}

function withAudio(fn: (ctx: AudioContext) => void): void {
  if (!isSoundEnabled()) return;
  const ctx = getAudioContext();
  if (!ctx) return;
  try {
    fn(ctx);
  } catch {
    // ignore Web Audio playback errors
  }
}

export function playMarkSound(): void {
  withAudio((ctx) => {
    playTone(ctx, { freq: 523.25, duration: 0.08, type: 'triangle', gain: 0.12 });
    playTone(ctx, { freq: 659.25, duration: 0.12, delay: 0.055, type: 'sine', gain: 0.12 });
  });
}

export function playUnmarkSound(): void {
  withAudio((ctx) => {
    playTone(ctx, { freq: 420, freqEnd: 300, duration: 0.09, type: 'sine', gain: 0.09 });
  });
}

export function playTileTakenSound(mode: RoomMode): void {
  withAudio((ctx) => {
    if (mode === 'Lockout') {
      // Punchy two-tone alert chime so stolen/locked tiles are unmistakable
      playTone(ctx, { freq: 659.25, duration: 0.09, type: 'triangle', gain: 0.14 });
      playTone(ctx, { freq: 880, duration: 0.16, delay: 0.08, type: 'triangle', gain: 0.14 });
      return;
    }
    if (mode === 'Coop') {
      // Warm harmonic chime for cooperative team progress
      playTone(ctx, { freq: 523.25, duration: 0.14, type: 'sine', gain: 0.1 });
      playTone(ctx, { freq: 783.99, duration: 0.18, delay: 0.04, type: 'sine', gain: 0.1 });
      return;
    }
    if (mode === 'Blitz') {
      // Crisp, energetic ping for fast-paced Blitz mode
      playTone(ctx, { freq: 698.46, duration: 0.075, type: 'triangle', gain: 0.12 });
      playTone(ctx, { freq: 880, duration: 0.11, delay: 0.055, type: 'sine', gain: 0.12 });
      return;
    }
    // Classic: light, unobtrusive pop
    playTone(ctx, { freq: 587.33, duration: 0.08, type: 'sine', gain: 0.075 });
  });
}

export function playBingoSound(blackout = false): void {
  withAudio((ctx) => {
    const notes = [523.25, 659.25, 783.99, 1046.5];
    notes.forEach((freq, idx) => {
      playTone(ctx, {
        freq,
        duration: idx === notes.length - 1 ? 0.34 : 0.13,
        delay: idx * 0.085,
        type: 'triangle',
        gain: 0.14,
      });
    });

    if (blackout) {
      playTone(ctx, { freq: 1318.51, duration: 0.2, delay: 0.36, type: 'triangle', gain: 0.14 });
      playTone(ctx, { freq: 1567.98, duration: 0.42, delay: 0.46, type: 'sine', gain: 0.15 });
    }
  });
}

export function playTimeWarningSound(urgent = false): void {
  withAudio((ctx) => {
    if (urgent) {
      // Sharper triple-chime for <1m remaining
      playTone(ctx, { freq: 880, duration: 0.09, delay: 0, type: 'triangle', gain: 0.14 });
      playTone(ctx, { freq: 880, duration: 0.09, delay: 0.14, type: 'triangle', gain: 0.14 });
      playTone(ctx, { freq: 1046.5, duration: 0.18, delay: 0.28, type: 'triangle', gain: 0.15 });
      return;
    }
    // Gentle double-chime for 5m warning
    playTone(ctx, { freq: 587.33, duration: 0.12, delay: 0, type: 'sine', gain: 0.1 });
    playTone(ctx, { freq: 783.99, duration: 0.16, delay: 0.13, type: 'sine', gain: 0.1 });
  });
}

export function playSessionEventSound(event: 'opened' | 'closed'): void {
  withAudio((ctx) => {
    if (event === 'opened') {
      playTone(ctx, { freq: 440, duration: 0.11, delay: 0, type: 'sine', gain: 0.11 });
      playTone(ctx, { freq: 554.37, duration: 0.11, delay: 0.09, type: 'sine', gain: 0.11 });
      playTone(ctx, { freq: 659.25, duration: 0.22, delay: 0.18, type: 'triangle', gain: 0.12 });
      return;
    }
    playTone(ctx, { freq: 587.33, duration: 0.12, delay: 0, type: 'sine', gain: 0.1 });
    playTone(ctx, { freq: 440, duration: 0.24, delay: 0.11, type: 'sine', gain: 0.1 });
  });
}
