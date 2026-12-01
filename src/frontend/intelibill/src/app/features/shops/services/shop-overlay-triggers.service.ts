import { Injectable, signal } from '@angular/core';

/** Lightweight signal bridge so routed shop pages can request shell-hosted modals like Add Shop. */
@Injectable({ providedIn: 'root' })
export class ShopOverlayTriggersService {
  readonly openCreateShopTick = signal(0);

  requestCreateShop(): void {
    this.openCreateShopTick.update((tick) => tick + 1);
  }
}
