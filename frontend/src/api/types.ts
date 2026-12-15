import type { RoomTheme } from '../lib/themes';

export type RoomRole = 'Player' | 'GameMaster' | 'Owner';
export type RoomMode = 'Classic' | 'Lockout' | 'Coop' | 'Blitz';
export type EntryStatus = 'Active' | 'Suggested' | 'Retired';
export type SessionStatus = 'Scheduled' | 'Open' | 'Closed' | 'Cancelled';

export interface User {
  id: number;
  username: string;
  displayName: string;
  isAdmin: boolean;
  allowRoomCreation: boolean;
}

export interface RoomSummary {
  id: number;
  name: string;
  slug: string;
  description: string;
  mode: RoomMode;
  theme: RoomTheme;
  boardSize: number;
  freeCenter: boolean;
  timeZone: string;
  myRole: RoomRole;
  activeEntries: number;
  memberCount: number;
  openSession: {
    id: number;
    number: number;
    title: string;
    closesAt: string | null;
  } | null;
  nextSessionAt: string | null;
}

export interface RoomDetail {
  id: number;
  name: string;
  slug: string;
  description: string;
  mode: RoomMode;
  theme: RoomTheme;
  boardSize: number;
  freeCenter: boolean;
  timeZone: string;
  avoidRepeats: boolean;
  allowSuggestions: boolean;
  defaultDurationMinutes: number;
  pointsPerMark: number;
  pointsPerLine: number;
  firstBingoBonus: number;
  blackoutBonus: number;
  archived: boolean;
  createdAt: string;
  myRole: RoomRole;
}

export interface RoomMember {
  userId: number;
  username: string;
  displayName: string;
  role: RoomRole;
  joinedAt: string;
}

export interface RoomEntry {
  id: number;
  roomId: number;
  text: string;
  status: EntryStatus;
  createdBy: string | null;
  createdByUserId: number | null;
  createdAt: string;
}

export interface Invite {
  id: number;
  code: string;
  role: RoomRole;
  createdAt: string;
  expiresAt: string | null;
  maxUses: number | null;
  uses: number;
  revoked: boolean;
}

export interface Schedule {
  id: number;
  roomId: number;
  daysMask: number;
  localStart: string;
  durationMinutes: number;
  enabled: boolean;
  lastFiredAt: string | null;
}

export interface UpcomingOccurrence {
  type: 'recurring' | 'scheduled';
  scheduleId: number | null;
  sessionId: number | null;
  title: string | null;
  startsAt: string;
  closesAt: string;
}

export interface SessionListItem {
  id: number;
  number: number;
  title: string;
  status: SessionStatus;
  startsAt: string;
  closesAt: string | null;
  openedAt: string | null;
  closedAt: string | null;
  boardSize: number;
  freeCenter: boolean;
  winner: string | null;
}

export interface SessionEntryItem {
  index: number;
  text: string;
  rejected: boolean;
}

export interface MarkItem {
  id: number;
  entryIndex: number;
  markedAt: string;
  rejected: boolean;
}

export interface StandingItem {
  userId: number;
  username: string;
  displayName: string;
  marks: number;
  lines: number;
  completedLineKeys: string[];
  firstBingo: boolean;
  blackout: boolean;
  points: number;
  rank: number;
}

export interface FeedItem {
  id: number;
  userId: number;
  displayName: string;
  entryIndex: number;
  entryText: string;
  markedAt: string;
  rejected: boolean;
}

export interface SessionDetail {
  session: {
    id: number;
    roomId: number;
    number: number;
    title: string;
    status: SessionStatus;
    mode: RoomMode;
    startsAt: string;
    closesAt: string | null;
    openedAt: string | null;
    closedAt: string | null;
    boardSize: number;
    freeCenter: boolean;
    pointsPerMark: number;
    pointsPerLine: number;
    firstBingoBonus: number;
    blackoutBonus: number;
  };
  entries: SessionEntryItem[];
  myCard: number[] | null;
  myMarks: MarkItem[];
  claims: { entryIndex: number; userId: number; displayName: string; markId: number }[];
  standings: StandingItem[];
  feed: FeedItem[];
}

export interface PlayerCardView {
  userId: number;
  displayName: string;
  layout: number[];
  marks: MarkItem[];
}

export interface LeaderboardRow {
  rank: number;
  userId: number;
  username: string;
  displayName: string;
  totalPoints: number;
  sessionsPlayed: number;
  totalLines: number;
  firstBingos: number;
  blackouts: number;
  totalMarks: number;
  avgPoints: number;
  recentPoints: number[];
}

export interface AdminUser {
  id: number;
  username: string;
  displayName: string;
  isAdmin: boolean;
  isDisabled: boolean;
  createdAt: string;
  lastLoginAt: string | null;
  roomCount: number;
}

export interface AdminRoom {
  id: number;
  name: string;
  slug: string;
  mode: RoomMode;
  theme: RoomTheme;
  boardSize: number;
  freeCenter: boolean;
  timeZone: string;
  archived: boolean;
  createdAt: string;
  memberCount: number;
  entryCount: number;
  sessionCount: number;
}
