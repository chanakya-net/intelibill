export interface AuditEventActorDto {
  readonly kind: string;
  readonly userId: string | null;
  readonly role: string | null;
  readonly deviceId: string | null;
}

export interface AuditEventEntityDto {
  readonly type: string;
  readonly id: string;
}

export interface AuditEventChangeDto {
  readonly field: string;
  readonly from?: string | null;
  readonly to?: string | null;
  readonly changed?: boolean;
}

export interface AuditEventDto {
  readonly v: number;
  readonly id: string;
  readonly shopId: string;
  readonly occurredAt: string;
  readonly actor: AuditEventActorDto;
  readonly action: string;
  readonly category: string;
  readonly entity: AuditEventEntityDto;
  readonly traceId: string | null;
  readonly changes?: readonly AuditEventChangeDto[];
  readonly summary?: Readonly<Record<string, string>>;
  readonly context?: Readonly<Record<string, string>>;
  readonly truncated?: boolean;
}

export interface ListAuditEventsResponse {
  readonly items: readonly AuditEventDto[];
  readonly nextCursor: string | null;
  readonly searchWindowDays: number;
}

export interface ListAuditEventsQuery {
  readonly from?: string;
  readonly to?: string;
  readonly action?: string;
  readonly entityType?: string;
  readonly entityId?: string;
  readonly actorUserId?: string;
  readonly cursor?: string;
  readonly limit?: number;
}
