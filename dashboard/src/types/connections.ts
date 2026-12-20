export interface ConnectionEntry {
  id: number;
  timestamp: string;
  ended: boolean;
  rejected: boolean;
  failed: boolean;
  failReason: string | null;
  inbound: string | null;
  mode: string | null;
  route: string | null;
  clientProto: string | null;
  targetProto: string | null;
  targetHost: string | null;
  incomingSent: number;
  incomingReceived: number;
  outgoingSent: number;
  outgoingReceived: number;
  durationMs: number | null;
}

export interface ConnectionPayload {
  entry: ConnectionEntry;
  maxEntries: number;
}

export interface ConnectionHistoryEntryDto {
  kind: 'started' | 'update' | 'ended';
  entry: ConnectionEntry;
}

export interface ConnectionHistoryDto {
  entries: ConnectionHistoryEntryDto[];
}
