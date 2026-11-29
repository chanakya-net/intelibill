import { ChangeDetectionStrategy, Component, ElementRef, EventEmitter, Input, Output, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { IbKbdComponent } from '@intelibill/ui';
import { TranslocoPipe } from '@jsverse/transloco';
import { LucideSearch, LucideX } from '@lucide/angular';

export type UserRoleFilter = 'all' | 'owner' | 'manager' | 'staff';

interface RoleOption {
  readonly label: string;
  readonly value: UserRoleFilter;
}

@Component({
  selector: 'app-users-filter-bar',
  standalone: true,
  imports: [FormsModule, IbKbdComponent, LucideSearch, LucideX, TranslocoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './users-filter-bar.component.html',
  styleUrl: './users-filter-bar.component.scss',
})
export class UsersFilterBarComponent {
  private readonly searchInput = viewChild<ElementRef<HTMLInputElement>>('searchInput');

  @Input({ required: true }) searchValue = '';
  @Input({ required: true }) roleFilter: UserRoleFilter = 'all';

  @Output() searchValueChange = new EventEmitter<string>();
  @Output() roleFilterChange = new EventEmitter<UserRoleFilter>();

  readonly roleOptions: RoleOption[] = [
    { label: 'common.all', value: 'all' },
    { label: 'users.owner', value: 'owner' },
    { label: 'users.manager', value: 'manager' },
    { label: 'users.staff', value: 'staff' },
  ];

  focusSearch(): void {
    this.searchInput()?.nativeElement.focus();
  }

  onSearchInput(event: Event): void {
    const input = event.target as HTMLInputElement | null;
    if (input) {
      this.onSearchChange(input.value);
    }
  }

  onSearchChange(value: string): void {
    this.searchValueChange.emit(value);
  }

  onRoleChange(roleFilter: UserRoleFilter): void {
    this.roleFilterChange.emit(roleFilter);
  }

  clearSearch(): void {
    this.onSearchChange('');
  }
}
