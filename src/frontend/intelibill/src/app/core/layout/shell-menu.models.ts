import type { LucideIconData } from '@lucide/angular';
import type { SupportedLanguage } from '../i18n/language.constants';

export interface ShellMenuItem {
  label?: string;
  icon?: string;
  routerLink?: string[];
  disabled?: boolean;
  items?: ShellMenuItem[];
  command?: (event?: unknown) => void;
}

export interface ShellNavItem {
  readonly id: string;
  readonly label: string;
  readonly route: string;
  readonly icon: LucideIconData;
  readonly exact?: boolean;
  readonly shortcut?: readonly string[];
  readonly badgeDot?: boolean;
}

export interface ShellNavGroup {
  readonly id: string;
  readonly label: string;
  readonly items: readonly ShellNavItem[];
}

export interface ShellProfileAction {
  readonly id: string;
  readonly label: string;
  readonly icon: LucideIconData;
  readonly disabled?: boolean;
  readonly danger?: boolean;
  readonly run: () => void;
}

export interface ShellProfileCallbacks {
  onLanguageSelected: (language: SupportedLanguage) => void;
  closeMenus: () => void;
  isSigningOut: boolean;
  navigate: (path: string) => void;
  onSignOut: () => void;
  hasShops: boolean;
  onOpenAddShop: () => void;
  onOpenManageShop: () => void;
  onOpenChangePassword: () => void;
}
