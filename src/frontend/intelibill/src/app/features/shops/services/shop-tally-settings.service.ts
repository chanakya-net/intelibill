import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { defer, finalize } from 'rxjs';
import { SHOP_ENDPOINTS } from '../../../core/auth/auth.constants';
import { AuthService } from '../../../core/auth/auth.service';
import { ScopeMismatchError, scopedRequestContext } from '../../../core/context/scoped-request';
import { ShopContextService } from '../../../core/context/shop-context.service';

export interface ShopTallySettings {
  readonly shopId: string;
  readonly companyName: string | null;
  readonly version: number;
}

export interface UpdateShopTallySettingsRequest {
  readonly companyName: string | null;
  readonly expectedVersion: number;
}

@Injectable({ providedIn: 'root' })
export class ShopTallySettingsService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly context = inject(ShopContextService);

  activeShopId(): string | null {
    return this.auth.session()?.activeShopId ?? null;
  }

  role(): string {
    const session = this.auth.session();
    return session?.shops.find((s) => s.shopId === session.activeShopId)?.role.toLowerCase() ?? '';
  }

  scopeIdentity(): string {
    const scope = this.context.scope();
    return scope ? `${scope.userId}:${scope.shopId}:${scope.epoch}` : '';
  }

  get(shopId: string) {
    return defer(() =>
      this.http.get<ShopTallySettings>(SHOP_ENDPOINTS.tallySettings(shopId), {
        context: scopedRequestContext(this.owner(shopId)),
      }),
    );
  }

  update(shopId: string, body: UpdateShopTallySettingsRequest) {
    return defer(() => {
      const owner = this.owner(shopId);
      if (this.role() !== 'owner') {
        throw new ScopeMismatchError();
      }

      const mutation = this.context.beginMutation();
      return this.http
        .put<ShopTallySettings>(SHOP_ENDPOINTS.tallySettings(shopId), body, {
          context: scopedRequestContext(owner),
        })
        .pipe(finalize(() => mutation.release()));
    });
  }

  private owner(shopId: string): { userId: string; shopId: string } {
    const scope = this.context.scope();
    if (
      !scope ||
      scope.shopId !== shopId ||
      shopId !== this.activeShopId() ||
      scope.userId !== this.auth.session()?.user.id
    ) {
      throw new ScopeMismatchError();
    }

    return { userId: scope.userId, shopId };
  }
}
