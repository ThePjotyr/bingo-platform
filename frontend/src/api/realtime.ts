import * as signalR from '@microsoft/signalr';

export type RoomEventHandler = () => void;

export interface BingoEventCallbacks {
  onSessionChanged: RoomEventHandler;
  onMarkChanged: RoomEventHandler;
  onEntriesChanged: RoomEventHandler;
  onBingoAchieved: (payload: { displayName: string; lines: number; firstBingo: boolean; blackout: boolean }) => void;
}

export async function connectToRoom(roomId: number, callbacks: BingoEventCallbacks): Promise<() => Promise<void>> {
  const connection = new signalR.HubConnectionBuilder()
    .withUrl('/hubs/room')
    .withAutomaticReconnect()
    .build();

  connection.on('SessionOpened', callbacks.onSessionChanged);
  connection.on('SessionClosed', callbacks.onSessionChanged);
  connection.on('MarkChanged', callbacks.onMarkChanged);
  connection.on('MarkRejected', callbacks.onMarkChanged);
  connection.on('EntryRejected', callbacks.onMarkChanged);
  connection.on('LeaderboardUpdated', callbacks.onMarkChanged);
  connection.on('EntriesChanged', callbacks.onEntriesChanged);
  connection.on('BingoAchieved', (payload: { displayName: string; lines: number; firstBingo: boolean; blackout: boolean }) => {
    callbacks.onBingoAchieved(payload);
  });

  connection.onreconnected(async () => {
    try {
      await connection.invoke('JoinRoom', roomId);
      callbacks.onSessionChanged();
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
