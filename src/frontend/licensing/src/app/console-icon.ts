import type { LucideIconData } from '@lucide/angular';
import type { LucideIconData as IconData } from '@lucide/icons';

// Dynamic icons consume the SVG data directly. Angular also requires a name for the host class.
export function consoleIcon(icon: IconData): LucideIconData {
  if (!icon.name) {
    throw new Error('A console icon must have a name.');
  }
  return { ...icon, name: icon.name };
}
