import { useEffect, useRef } from 'react';

interface ConfettiBurstProps {
  burstKey: number;
  blackout?: boolean;
}

interface Particle {
  x: number;
  y: number;
  vx: number;
  vy: number;
  size: number;
  color: string;
  rotation: number;
  vr: number;
  alpha: number;
}

const COLORS = ['#22d3ee', '#10b981', '#fbbf24', '#f472b6', '#818cf8', '#fb7185'];

export function ConfettiBurst({ burstKey, blackout = false }: ConfettiBurstProps) {
  const canvasRef = useRef<HTMLCanvasElement | null>(null);

  useEffect(() => {
    if (burstKey <= 0) return;
    if (typeof window === 'undefined') return;
    if (window.matchMedia?.('(prefers-reduced-motion: reduce)').matches) return;

    const canvas = canvasRef.current;
    if (!canvas) return;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;

    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    const width = window.innerWidth;
    const height = window.innerHeight;
    canvas.width = Math.floor(width * dpr);
    canvas.height = Math.floor(height * dpr);
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);

    const count = blackout ? 130 : 75;
    const originX = width * 0.5;
    const originY = height * 0.28;

    const particles: Particle[] = Array.from({ length: count }, (_, i) => {
      const angle = -Math.PI / 2 + (Math.random() - 0.5) * Math.PI * 1.15;
      const speed = 5 + Math.random() * (blackout ? 11 : 8.5);
      return {
        x: originX + (Math.random() - 0.5) * 140,
        y: originY + (Math.random() - 0.5) * 40,
        vx: Math.cos(angle) * speed,
        vy: Math.sin(angle) * speed - 2,
        size: 6 + Math.random() * 6,
        color: COLORS[i % COLORS.length] ?? '#22d3ee',
        rotation: Math.random() * Math.PI * 2,
        vr: (Math.random() - 0.5) * 0.25,
        alpha: 1,
      };
    });

    let rafId = 0;
    const startedAt = performance.now();
    const durationMs = 2600;

    const tick = (now: number) => {
      const elapsed = now - startedAt;
      ctx.clearRect(0, 0, width, height);

      for (const p of particles) {
        p.x += p.vx;
        p.y += p.vy;
        p.vx *= 0.985;
        p.vy = p.vy * 0.985 + 0.24;
        p.rotation += p.vr;
        if (elapsed > durationMs * 0.55) {
          p.alpha = Math.max(0, 1 - (elapsed - durationMs * 0.55) / (durationMs * 0.45));
        }

        ctx.save();
        ctx.globalAlpha = p.alpha;
        ctx.translate(p.x, p.y);
        ctx.rotate(p.rotation);
        ctx.fillStyle = p.color;
        ctx.fillRect(-p.size / 2, -p.size * 0.3, p.size, p.size * 0.6);
        ctx.restore();
      }

      if (elapsed < durationMs) {
        rafId = window.requestAnimationFrame(tick);
      } else {
        ctx.clearRect(0, 0, width, height);
      }
    };

    rafId = window.requestAnimationFrame(tick);

    return () => {
      window.cancelAnimationFrame(rafId);
      ctx.clearRect(0, 0, width, height);
    };
  }, [burstKey, blackout]);

  if (burstKey <= 0) return null;

  return <canvas ref={canvasRef} className="confetti-canvas" aria-hidden="true" />;
}
