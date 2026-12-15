import * as signalR from '@microsoft/signalr';

export type RoomEventHandler = () => void;
export type SessionEventType = 'opened' | 'closed' | 'reconnected';

export interface MarkChangedPayload {
  sessionId?: number;
  userId?: number;
  displayName?: string;
  markId?: number;
  entryIndex?: number;
  marked?: boolean;
  rejected?: boolean;
}

export interface BingoAchievedPayload {
  sessionId?: number;
  userId?: number;
  displayName: string;
  lines: number;
  firstBingo: boolean;
  blackout: boolean;
}

export interface BingoEventCallbacks {
  onSessionChanged: (event: SessionEventType) => void;
  onMarkChanged: (payload?: MarkChangedPayload) => void;
  onEntriesChanged: RoomEventHandler;
  onBingoAchieved: (payload: BingoAchievedPayload) => void;
}

export async function connectToRoom(roomId: number, callbacks: BingoEventCallbacks): Promise<() => Promise<void>> {
  const connection = new signalR.HubConnectionBuilder()
    .withUrl('/hubs/room')
    .withAutomaticReconnect()
    .build();

  connection.on('SessionOpened', () => callbacks.onSessionChanged('opened'));
  connection.on('SessionClosed', () => callbacks.onSessionChanged('closed'));
  connection.on('MarkChanged', (payload: MarkChangedPayload) => callbacks.onMarkChanged(payload));
  connection.on('MarkRejected', () => callbacks.onMarkChanged());
  connection.on('EntryRejected', () => callbacks.onMarkChanged());
  connection.on('LeaderboardUpdated', () => callbacks.onMarkChanged());
  connection.on('EntriesChanged', callbacks.onEntriesChanged);
  connection.on('RoomUpdated', callbacks.onEntriesChanged);
  connection.on('BingoAchieved', (payload: BingoAchievedPayload) => {
    callbacks.onBingoAchieved(payload);
  });

  connection.onreconnected(async () => {
    try {
      await connection.invoke('JoinRoom', roomId);
      callbacks.onSessionChanged('reconnected');
    } catch {
      // ignore reconnect join errors
    }
  });

  await connection.start();
  await connection.invoke('JoinRoom', roomId);

  return async () => {
    try {
      if (connection.state === signalR.HubConnectionState.Connected) {
        await connection.invoke('LeaveRoom', roomId);
      }
    } catch {
      // ignore leave errors on teardown
    }
    await connection.stop();
  };
}
