export type RoomTheme = 'cyan' | 'amber' | 'violet' | 'emerald' | 'rose' | 'sunset';

export const ROOM_THEMES: readonly { id: RoomTheme; label: string; swatch: string }[] = [
  { id: 'cyan', label: 'Neon Cyan', swatch: '#22d3ee' },
  { id: 'amber', label: 'Tavern Amber', swatch: '#f59e0b' },
  { id: 'violet', label: 'Arcane Violet', swatch: '#a78bfa' },
  { id: 'emerald', label: 'Forest Emerald', swatch: '#34d399' },
  { id: 'rose', label: 'Crimson Rose', swatch: '#fb7185' },
  { id: 'sunset', label: 'Solar Sunset', swatch: '#fb923c' },
];
