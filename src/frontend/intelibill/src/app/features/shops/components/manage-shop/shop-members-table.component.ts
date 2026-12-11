import { ChangeDetectionStrategy, Component, EventEmitter, Input, Output } from '@angular/core';
import { IbButtonDirective } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideTrash2 } from '@lucide/angular';

import type { ShopMemberDto, ShopRole } from '../../services/shop.service';

@Component({
  selector: 'app-shop-members-table',
  standalone: true,
  imports: [IbButtonDirective, LucideTrash2, TranslocoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './shop-members-table.component.html',
  styleUrl: './shop-members-table.component.scss',
})
export class ShopMembersTableComponent {
  @Input({ required: true }) members: readonly ShopMemberDto[] = [];
  @Input() currentUserRole = '';
  @Input() disabled = false;
  @Output() readonly roleChanged = new EventEmitter<{ userId: string; role: ShopRole }>();
  @Output() readonly memberRemoved = new EventEmitter<string>();

  readonly availableRoles: readonly ShopRole[] = ['Owner', 'Manager', 'Staff'];

  canManageMembers(): boolean {
    return this.currentUserRole.toLowerCase() === 'owner';
  }

  displayName(member: ShopMemberDto): string {
    return (
      member.fullName?.trim() ||
      [member.firstName, member.lastName].filter(Boolean).join(' ').trim() ||
      member.email?.trim() ||
      member.phoneNumber?.trim() ||
      member.userId
    );
  }

  roleLabelKey(role: string): string {
    const normalized = role.toLowerCase();
    return ['owner', 'manager', 'staff'].includes(normalized) ? `users.${normalized}` : 'shops.unknown';
  }

  onRoleChanged(userId: string, event: Event): void {
    const select = event.target as HTMLSelectElement | null;
    if (select) {
      this.roleChanged.emit({ userId, role: select.value });
    }
  }
}
