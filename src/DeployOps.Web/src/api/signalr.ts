import * as signalR from '@microsoft/signalr';

let connection: signalR.HubConnection | null = null;

export function getDeployHubConnection(): signalR.HubConnection {
  if (!connection) {
    connection = new signalR.HubConnectionBuilder()
      .withUrl('/hubs/deploy')
      .withAutomaticReconnect([0, 1000, 3000, 5000])
      .configureLogging(signalR.LogLevel.Warning)
      .build();
  }
  return connection;
}

export async function ensureHubStarted(): Promise<signalR.HubConnection> {
  const conn = getDeployHubConnection();
  if (conn.state === signalR.HubConnectionState.Disconnected) {
    await conn.start();
  }
  return conn;
}
