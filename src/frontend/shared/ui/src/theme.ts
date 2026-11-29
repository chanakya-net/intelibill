import { definePreset } from '@primeuix/themes';
import Aura from '@primeuix/themes/aura';

export const INTELIBILL_PRIME_DARK_MODE_SELECTOR = '[data-theme="dark"]';

export const INTELIBILL_PRIME_PRESET = definePreset(Aura, {
  semantic: {
    primary: {
      50: '#fff1e8',
      100: '#ffe4d1',
      200: '#f3bfa3',
      300: '#ee9270',
      400: '#e57a54',
      500: '#c2410c',
      600: '#9a3412',
      700: '#7c2d12',
      800: '#5c1f0a',
      900: '#431407',
      950: '#290b03',
    },
    colorScheme: {
      light: {
        primary: {
          color: '#c2410c',
          inverseColor: '#ffffff',
          hoverColor: '#9a3412',
          activeColor: '#7c2d12',
        },
        surface: {
          0: '#ffffff',
          50: '#f7f7f5',
          100: '#f0efea',
          200: '#e4e2dc',
          300: '#cdc9bf',
          400: '#9ca3af',
          500: '#5c5c66',
          600: '#3f3f46',
          700: '#27272a',
          800: '#18181b',
          900: '#0f1115',
          950: '#090a0d',
        },
      },
      dark: {
        primary: {
          color: '#e57a54',
          inverseColor: '#180e0a',
          hoverColor: '#ee9270',
          activeColor: '#f4a282',
        },
        surface: {
          0: '#f3f4f6',
          50: '#d1d5db',
          100: '#9ca3af',
          200: '#6b7280',
          300: '#4b5563',
          400: '#37404f',
          500: '#262c36',
          600: '#1e232b',
          700: '#16191f',
          800: '#12151a',
          900: '#0f1115',
          950: '#090a0d',
        },
      },
    },
  },
});

export const INTELIBILL_PRIME_CSS_LAYER = {
  name: 'primeng',
  order: 'theme, base, primeng',
};
