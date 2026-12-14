import { create } from 'zustand';
import { api } from '../api/client';
import type { User } from '../api/types';

interface AuthState {
  user: User | null;
  loading: boolean;
  loadMe: () => Promise<void>;
  login: (username: string, password: string) => Promise<void>;
  register: (payload: { username: string; password: string; displayName: string; inviteCode: string }) => Promise<number>;
  updateDisplayName: (displayName: string) => Promise<void>;
  logout: () => Promise<void>;
}

export const useAuthStore = create<AuthState>((set) => ({
  user: null,
  loading: true,
  loadMe: async () => {
    try {
      const user = await api.me();
      set({ user, loading: false });
    } catch {
      set({ user: null, loading: false });
    }
  },
  login: async (username, password) => {
    const res = await api.login(username, password);
    set({ user: res.user, loading: false });
  },
  register: async (payload) => {
    const res = await api.register(payload);
    set({ user: res.user, loading: false });
    return res.joinedRoom.id;
  },
  updateDisplayName: async (displayName) => {
    const user = await api.updateMe(displayName);
    set({ user });
  },
  logout: async () => {
    await api.logout();
    set({ user: null });
  },
}));
