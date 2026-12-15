import type {
  AdminRoom,
  AdminUser,
  Invite,
  LeaderboardRow,
  PlayerCardView,
  RoomDetail,
  RoomEntry,
  RoomMember,
  RoomSummary,
  RoomMode,
  Schedule,
  SessionDetail,
  SessionListItem,
  UpcomingOccurrence,
  User,
} from './types';
import type { RoomTheme } from '../lib/themes';

export class ApiError extends Error {
  readonly status: number;

  constructor(status: number, message: string) {
    super(message);
    this.status = status;
  }
}

async function request<T>(url: string, init: RequestInit = {}): Promise<T> {
  const headers = new Headers(init.headers);
  headers.set('X-Bingo-Request', '1');
  if (init.body !== undefined && !headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json');
  }

  const res = await fetch(url, {
    ...init,
    credentials: 'include',
    headers,
  });

  if (!res.ok) {
    let message = `Request failed (${res.status})`;
    try {
      const data = (await res.json()) as { error?: string };
      if (data.error) {
        message = data.error;
      }
    } catch {
      // ignore non-json error bodies
    }
    throw new ApiError(res.status, message);
  }

  if (res.status === 204) {
    return undefined as T;
  }

  return (await res.json()) as T;
}

export const api = {
  me: () => request<User>('/api/auth/me'),
  updateMe: (displayName: string) =>
    request<User>('/api/auth/me', {
      method: 'PATCH',
      body: JSON.stringify({ displayName }),
    }),
  login: (username: string, password: string) =>
    request<{ user: User }>('/api/auth/login', {
      method: 'POST',
      body: JSON.stringify({ username, password }),
    }),
  register: (payload: { username: string; password: string; displayName: string; inviteCode: string }) =>
    request<{ user: User; joinedRoom: { id: number; name: string; slug: string } }>('/api/auth/register', {
      method: 'POST',
      body: JSON.stringify(payload),
    }),
  logout: () => request<{ ok: boolean }>('/api/auth/logout', { method: 'POST' }),
  changePassword: (currentPassword: string, newPassword: string) =>
    request<{ ok: boolean }>('/api/auth/password', {
      method: 'POST',
      body: JSON.stringify({ currentPassword, newPassword }),
    }),
  redeemInvite: (code: string) =>
    request<{ roomId: number; roomName: string; alreadyMember: boolean }>(
      `/api/invites/${encodeURIComponent(code)}/redeem`,
      { method: 'POST' },
    ),

  listRooms: () => request<RoomSummary[]>('/api/rooms'),
  createRoom: (payload: { name: string; description?: string; boardSize?: number; freeCenter?: boolean; timeZone?: string; mode?: RoomMode; theme?: RoomTheme }) =>
    request<RoomDetail>('/api/rooms', { method: 'POST', body: JSON.stringify(payload) }),
  getRoom: (roomId: number) => request<RoomDetail>(`/api/rooms/${roomId}`),
  updateRoom: (roomId: number, payload: Partial<Omit<RoomDetail, 'id' | 'slug' | 'createdAt' | 'myRole'>>) =>
    request<RoomDetail>(`/api/rooms/${roomId}`, { method: 'PATCH', body: JSON.stringify(payload) }),
  deleteRoom: (roomId: number) => request<{ ok: boolean }>(`/api/rooms/${roomId}`, { method: 'DELETE' }),

  listMembers: (roomId: number) => request<RoomMember[]>(`/api/rooms/${roomId}/members`),
  updateMemberRole: (roomId: number, userId: number, role: string) =>
    request<{ userId: number; role: string }>(`/api/rooms/${roomId}/members/${userId}`, {
      method: 'PATCH',
      body: JSON.stringify({ role }),
    }),
  removeMember: (roomId: number, userId: number) =>
    request<{ ok: boolean }>(`/api/rooms/${roomId}/members/${userId}`, { method: 'DELETE' }),

  listEntries: (roomId: number) => request<RoomEntry[]>(`/api/rooms/${roomId}/entries`),
  addEntry: (roomId: number, text: string) =>
    request<RoomEntry>(`/api/rooms/${roomId}/entries`, { method: 'POST', body: JSON.stringify({ text }) }),
  bulkAddEntries: (roomId: number, lines: string) =>
    request<{ added: number }>(`/api/rooms/${roomId}/entries/bulk`, { method: 'POST', body: JSON.stringify({ lines }) }),
  suggestEntry: (roomId: number, text: string) =>
    request<RoomEntry>(`/api/rooms/${roomId}/entries/suggest`, { method: 'POST', body: JSON.stringify({ text }) }),
  updateEntry: (entryId: number, payload: { text?: string; status?: string }) =>
    request<RoomEntry>(`/api/entries/${entryId}`, { method: 'PATCH', body: JSON.stringify(payload) }),
  deleteEntry: (entryId: number) => request<{ ok: boolean }>(`/api/entries/${entryId}`, { method: 'DELETE' }),
  approveEntry: (entryId: number) => request<RoomEntry>(`/api/entries/${entryId}/approve`, { method: 'POST' }),

  listInvites: (roomId: number) => request<Invite[]>(`/api/rooms/${roomId}/invites`),
  createInvite: (roomId: number, payload: { expiresInDays?: number | null; maxUses?: number | null; role?: string }) =>
    request<Invite>(`/api/rooms/${roomId}/invites`, { method: 'POST', body: JSON.stringify(payload) }),
  revokeInvite: (inviteId: number) => request<{ ok: boolean }>(`/api/invites/${inviteId}`, { method: 'DELETE' }),

  listSchedules: (roomId: number) => request<Schedule[]>(`/api/rooms/${roomId}/schedules`),
  createSchedule: (roomId: number, payload: { daysMask: number; localStart: string; durationMinutes?: number; enabled?: boolean }) =>
    request<Schedule>(`/api/rooms/${roomId}/schedules`, { method: 'POST', body: JSON.stringify(payload) }),
  updateSchedule: (scheduleId: number, payload: Partial<{ daysMask: number; localStart: string; durationMinutes: number; enabled: boolean }>) =>
    request<Schedule>(`/api/schedules/${scheduleId}`, { method: 'PATCH', body: JSON.stringify(payload) }),
  deleteSchedule: (scheduleId: number) => request<{ ok: boolean }>(`/api/schedules/${scheduleId}`, { method: 'DELETE' }),
  getUpcoming: (roomId: number) => request<UpcomingOccurrence[]>(`/api/rooms/${roomId}/upcoming`),

  listSessions: (roomId: number) => request<SessionListItem[]>(`/api/rooms/${roomId}/sessions`),
  clearRoomHistory: (roomId: number, includeOpen = false) =>
    request<{ deleted: number }>(`/api/rooms/${roomId}/sessions?includeOpen=${includeOpen}`, { method: 'DELETE' }),
  deleteSession: (sessionId: number) =>
    request<{ ok: boolean }>(`/api/sessions/${sessionId}`, { method: 'DELETE' }),
  getCurrentSession: (roomId: number) =>
    request<{ session: { id: number; number: number; title: string; closesAt: string | null } | null }>(
      `/api/rooms/${roomId}/sessions/current`,
    ),
  createSession: (roomId: number, payload: { title?: string; durationMinutes?: number; startsAt?: string; openNow?: boolean }) =>
    request<{ id: number; number: number; title: string; status: string }>(`/api/rooms/${roomId}/sessions`, {
      method: 'POST',
      body: JSON.stringify(payload),
    }),
  openSession: (sessionId: number) => request<{ id: number; status: string }>(`/api/sessions/${sessionId}/open`, { method: 'POST' }),
  closeSession: (sessionId: number) => request<{ id: number; status: string }>(`/api/sessions/${sessionId}/close`, { method: 'POST' }),
  cancelSession: (sessionId: number) => request<{ id: number; status: string }>(`/api/sessions/${sessionId}/cancel`, { method: 'POST' }),
  getSessionDetail: (sessionId: number) => request<SessionDetail>(`/api/sessions/${sessionId}`),
  getPlayerCard: (sessionId: number, userId: number) => request<PlayerCardView>(`/api/sessions/${sessionId}/cards/${userId}`),

  markCell: (sessionId: number, entryIndex: number) =>
    request<{ id: number; entryIndex: number; markedAt: string }>(`/api/sessions/${sessionId}/marks/${entryIndex}`, { method: 'POST' }),
  unmarkCell: (sessionId: number, entryIndex: number) =>
    request<{ ok: boolean }>(`/api/sessions/${sessionId}/marks/${entryIndex}`, { method: 'DELETE' }),
  rejectMark: (sessionId: number, markId: number) =>
    request<{ id: number; rejected: boolean }>(`/api/sessions/${sessionId}/marks/${markId}/reject`, { method: 'POST' }),
  restoreMark: (sessionId: number, markId: number) =>
    request<{ id: number; rejected: boolean }>(`/api/sessions/${sessionId}/marks/${markId}/restore`, { method: 'POST' }),
  rejectEntry: (sessionId: number, entryIndex: number) =>
    request<{ index: number; rejected: boolean }>(`/api/sessions/${sessionId}/entries/${entryIndex}/reject`, { method: 'POST' }),
  restoreEntry: (sessionId: number, entryIndex: number) =>
    request<{ index: number; rejected: boolean }>(`/api/sessions/${sessionId}/entries/${entryIndex}/restore`, { method: 'POST' }),

  getRoomLeaderboard: (roomId: number, range: 'all' | '90d' = 'all') =>
    request<LeaderboardRow[]>(`/api/rooms/${roomId}/leaderboard?range=${range}`),
  getGlobalLeaderboard: (range: 'all' | '90d' = 'all') =>
    request<LeaderboardRow[]>(`/api/leaderboard?range=${range}`),

  adminListUsers: () => request<AdminUser[]>('/api/admin/users'),
  adminUpdateUser: (userId: number, payload: { isAdmin?: boolean; isDisabled?: boolean; newPassword?: string; displayName?: string }) =>
    request<AdminUser>(`/api/admin/users/${userId}`, { method: 'PATCH', body: JSON.stringify(payload) }),
  adminDeleteUser: (userId: number) =>
    request<{ ok: boolean }>(`/api/admin/users/${userId}`, { method: 'DELETE' }),
  adminListRooms: () => request<AdminRoom[]>('/api/admin/rooms'),
};
