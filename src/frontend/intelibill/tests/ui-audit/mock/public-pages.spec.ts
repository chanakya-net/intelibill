import { expect, test, type Page } from '@playwright/test';

import { AUTH_ENDPOINTS } from '../../../src/app/core/auth/auth.constants';
import { SUPPORTED_LANGUAGES } from '../../../src/app/core/i18n/language.constants';
import {
  APPROVED_PALETTES,
  expectAxeColorContrastClean,
  expectCloseRgb,
  expectContrastAtLeast,
  hexToCssRgb,
  hexToRgb,
  sampleElementColors,
  switchPaletteViaSiblingTab,
  type ApprovedPaletteSpec,
} from '../fixtures/palette-audit.helper';
import {
  mockAuthenticatedShellRequests,
  mockForgotPasswordDelayed,
  mockForgotPasswordError,
  mockForgotPasswordRateLimited,
  mockForgotPasswordSuccess,
  mockLoginDelayed,
  mockLoginError,
  mockLoginSuccess,
  mockLongTranslation,
  mockRegisterDelayed,
  mockRegisterError,
  mockRegisterSuccess,
  mockResetPasswordDelayed,
  mockResetPasswordInvalidToken,
  mockResetPasswordRateLimited,
  mockResetPasswordSuccess,
} from '../fixtures/auth.fixture';
import { AUDIT_VIEWPORTS } from '../support/layout-assertions';
import {
  assertActiveLocale,
  assertAuthenticatedDestination,
  assertAuthLayout,
  auditPublicPage,
  expectedError,
  fillRegisterForm,
  fillResetForm,
  isolatedLocalePage,
} from './public-pages.helpers';

const RESET_QUERY = '?email=audit%40example.com&token=valid-token';
const AUTH_ROUTES = ['/login', '/register', '/forgot-password', `/reset-password${RESET_QUERY}`] as const;
function viewportFor(projectName: string) {
  return projectName.includes('mobile') ? AUDIT_VIEWPORTS[0] : AUDIT_VIEWPORTS[1];
}

async function fillLoginForm(page: Page, password = 'correct-horse-battery'): Promise<void> {
  await page.locator('#identifier').fill('audit@example.com');
  await page.locator('#password').fill(password);
}

async function fillEmail(page: Page): Promise<void> {
  await page.locator('#email').fill('audit@example.com');
}

test.describe('public-pages: login', () => {
  test('renders default layout', async ({ page }, info) => {
    await auditPublicPage(page, '/login', undefined, async (current) => {
      await assertAuthLayout(current, viewportFor(info.project.name));
      await expect(current.locator('#identifier')).toBeVisible();
    });
  });

  test('shows validation errors', async ({ page }) => {
    await auditPublicPage(page, '/login', undefined, async (current) => {
      await current.locator('button[type="submit"]').click();
      await expect(current.locator('.ib-auth-field-error').first()).toBeVisible();
    });
  });

  test('shows submitting state', async ({ page }) => {
    await auditPublicPage(page, '/login', mockLoginDelayed, async (current) => {
      await fillLoginForm(current);
      await current.locator('button[type="submit"]').click();
      await expect(current.locator('.ib-auth-form-overlay')).toBeVisible();
    });
  });

  test('shows server error', async ({ page }) => {
    await auditPublicPage(page, '/login', mockLoginError, async (current) => {
      await fillLoginForm(current, 'wrong-password');
      await current.locator('button[type="submit"]').click();
      await expect(current.getByText('The email or password is incorrect.')).toBeVisible();
    }, expectedError(AUTH_ENDPOINTS.login, 401));
  });

  test('shows reset success feedback', async ({ page }) => {
    await auditPublicPage(page, '/login?passwordReset=success', undefined, async (current) => {
      await expect(current.getByText('Your password has been reset. Please sign in with your new password.')).toBeVisible();
    });
  });

  test('reaches the expected protected destination', async ({ page }) => {
    await auditPublicPage(page, '/login', async (current) => {
      await mockAuthenticatedShellRequests(current);
      await mockLoginSuccess(current);
    }, async (current) => {
      await fillLoginForm(current);
      await current.locator('button[type="submit"]').click();
      await assertAuthenticatedDestination(current);
    });
  });
});

test.describe('public-pages: register', () => {
  test('renders default layout', async ({ page }, info) => {
    await auditPublicPage(page, '/register', undefined, (current) => assertAuthLayout(current, viewportFor(info.project.name)));
  });

  test('shows validation errors', async ({ page }) => {
    await auditPublicPage(page, '/register', undefined, async (current) => {
      await current.locator('#email').fill('not-an-email');
      await current.locator('button[type="submit"]').click();
      await expect(current.getByText('Enter a valid email address.')).toBeVisible();
    });
  });

  test('shows submitting state', async ({ page }) => {
    await auditPublicPage(page, '/register', mockRegisterDelayed, async (current) => {
      await fillRegisterForm(current);
      await current.locator('button[type="submit"]').click();
      await expect(current.locator('button[type="submit"]')).toBeDisabled();
    });
  });

  test('shows server error', async ({ page }) => {
    await auditPublicPage(page, '/register', mockRegisterError, async (current) => {
      await fillRegisterForm(current);
      await current.locator('button[type="submit"]').click();
      await expect(
        current.getByText(
          'Verification email is unavailable or this address cannot be used. Try again later or contact support.',
        ),
      ).toBeVisible();
    }, expectedError(AUTH_ENDPOINTS.requestEmailEnrollment, 503));
  });

  test('shows inbox confirmation after requesting verification', async ({ page }) => {
    await auditPublicPage(page, '/register', mockRegisterSuccess, async (current) => {
      await fillRegisterForm(current);
      await current.locator('button[type="submit"]').click();
      await expect(current.locator('#register-title')).toHaveText('Check your inbox');
      await expect(current.locator('.register-inbox')).toContainText('audit@example.com');
    });
  });
});

test.describe('public-pages: forgot password', () => {
  test('renders default layout', async ({ page }, info) => {
    await auditPublicPage(page, '/forgot-password', undefined, (current) => assertAuthLayout(current, viewportFor(info.project.name)));
  });

  test('shows validation errors', async ({ page }) => {
    await auditPublicPage(page, '/forgot-password', undefined, async (current) => {
      await current.locator('#email').fill('not-an-email');
      await current.locator('button[type="submit"]').click();
      await expect(current.getByText('Enter a valid email address.')).toBeVisible();
    });
  });

  test('shows submitting state', async ({ page }) => {
    await auditPublicPage(page, '/forgot-password', mockForgotPasswordDelayed, async (current) => {
      await fillEmail(current);
      await current.locator('button[type="submit"]').click();
      await expect(current.locator('form.ib-form-busy')).toBeVisible();
      await expect(current.locator('button[type="submit"]')).toBeDisabled();
    });
  });

  test('shows success feedback', async ({ page }) => {
    await auditPublicPage(page, '/forgot-password', mockForgotPasswordSuccess, async (current) => {
      await fillEmail(current);
      await current.locator('button[type="submit"]').click();
      await expect(current.getByText('We will send you a password reset link if your email is found in our records.')).toBeVisible();
    });
  });

  for (const [name, mock, message, status] of [
    ['rate-limited', mockForgotPasswordRateLimited, 'Too many attempts. Please try again later.', 429],
    ['server', mockForgotPasswordError, 'Unable to process your request. Please try again.', 500],
  ] as const) {
    test(`shows ${name} error feedback`, async ({ page }) => {
      await auditPublicPage(page, '/forgot-password', mock, async (current) => {
        await fillEmail(current);
        await current.locator('button[type="submit"]').click();
        await expect(current.getByText(message)).toBeVisible();
      }, expectedError(AUTH_ENDPOINTS.requestPasswordReset, status));
    });
  }
});

test.describe('public-pages: reset password', () => {
  test('renders form and invalid-link state', async ({ page }, info) => {
    await auditPublicPage(
      page,
      `/reset-password${RESET_QUERY}`,
      undefined,
      (current) => assertAuthLayout(current, viewportFor(info.project.name))
    );
    await auditPublicPage(page, '/reset-password', undefined, async (current) => {
      await expect(current.getByText('This password reset link is invalid or has expired.')).toBeVisible();
    });
  });

  test('shows validation errors', async ({ page }) => {
    await auditPublicPage(page, `/reset-password${RESET_QUERY}`, undefined, async (current) => {
      await current.locator('#password').fill('longenough1');
      await current.locator('#confirmPassword').fill('different1');
      await current.locator('button[type="submit"]').click();
      await expect(current.getByText('Passwords do not match.')).toBeVisible();
    });
  });

  test('shows submitting state', async ({ page }) => {
    await auditPublicPage(page, `/reset-password${RESET_QUERY}`, mockResetPasswordDelayed, async (current) => {
      await fillResetForm(current);
      await current.locator('button[type="submit"]').click();
      await expect(current.locator('.ib-auth-form-overlay')).toBeVisible();
    });
  });

  test('returns to login with success feedback', async ({ page }) => {
    await auditPublicPage(page, `/reset-password${RESET_QUERY}`, mockResetPasswordSuccess, async (current) => {
      await fillResetForm(current);
      await current.locator('button[type="submit"]').click();
      await current.waitForURL('/login?passwordReset=success');
      await expect(current.getByText('Your password has been reset. Please sign in with your new password.')).toBeVisible();
    });
  });

  for (const [name, mock, message, status] of [
    ['invalid-token', mockResetPasswordInvalidToken, 'This password reset link is invalid or has expired.', 401],
    ['rate-limited', mockResetPasswordRateLimited, 'Too many attempts. Please try again later.', 429],
  ] as const) {
    test(`shows ${name} error feedback`, async ({ page }) => {
      await auditPublicPage(page, `/reset-password${RESET_QUERY}`, mock, async (current) => {
        await fillResetForm(current);
        await current.locator('button[type="submit"]').click();
        await expect(current.getByText(message)).toBeVisible();
      }, expectedError(AUTH_ENDPOINTS.confirmPasswordReset, status));
    });
  }
});

// eslint-disable-next-line max-lines-per-function -- Keep the suite title, hooks and project filters scoped to these tests.
test.describe('public-pages: locales and wildcard', () => {
  test('uses isolated locale setup, selected language, and long translations', async ({ page }, info) => {
    const viewport = viewportFor(info.project.name);
    for (const language of SUPPORTED_LANGUAGES) {
      for (const route of AUTH_ROUTES) {
        const localizedPage = await isolatedLocalePage(page.context(), language);
        try {
          await auditPublicPage(localizedPage, route, undefined, async (current) => {
            await assertActiveLocale(current, language);
            await assertAuthLayout(current, viewport);
          });
        } finally {
          await localizedPage.close();
        }
      }

      const wildcardPage = await isolatedLocalePage(page.context(), language);
      try {
        await auditPublicPage(wildcardPage, '/this-route-does-not-exist', undefined, async (current) => {
          await expect(current.locator('h1')).not.toHaveText('notFound.title');
          const width = await current.evaluate(() => document.documentElement.scrollWidth);
          expect(width).toBeLessThanOrEqual(viewport.width + 1);
        });
      } finally {
        await wildcardPage.close();
      }
    }

    const longLabelPage = await isolatedLocalePage(page.context(), 'hi-IN');
    try {
      await auditPublicPage(longLabelPage, '/login', async (current) => {
        await mockLongTranslation(current, 'hi-IN');
      }, async (current) => {
        await expect(current.locator('.ib-auth-card h1')).toHaveText(/Sign in to continue managing every detail/);
        await assertAuthLayout(current, viewport);
      });
    } finally {
      await longLabelPage.close();
    }
  });

  test('renders wildcard route without failures or overflow', async ({ page }, info) => {
    await auditPublicPage(page, '/this-route-does-not-exist', undefined, async (current) => {
      await expect(current.getByText('Page Not Found')).toBeVisible();
      await expect(current.getByRole('link', { name: 'Go Back' })).toBeVisible();
      const width = await current.evaluate(() => document.documentElement.scrollWidth);
      expect(width).toBeLessThanOrEqual(viewportFor(info.project.name).width + 1);
    });
  });

  test('themes all public auth and invitation pages, focus, validation, and desktop visual panel @palette-public', async ({
    page,
  }, info) => {
    const isMobile = info.project.name.includes('mobile');
    const targetSpec = isMobile ? APPROVED_PALETTES[3] : APPROVED_PALETTES[1];
    const targetMode = isMobile ? 'dark' : 'light';

    await auditPublicPage(page, '/login', undefined, async (current) => {
      await assertLoginDefaultAndSwitchedPalette(current, targetSpec, targetMode, isMobile);
    });

    const otherPublicRoutes = [
      '/register',
      '/forgot-password',
      `/reset-password${RESET_QUERY}`,
      '/auth/verify-email',
      '/auth/phone',
      '/invitations/accept',
    ] as const;

    for (const route of otherPublicRoutes) {
      await auditPublicPage(
        page,
        route,
        async (current) => {
          await seedPublicTheme(current, targetSpec.id, targetMode);
        },
        async (current) => {
          await assertPublicRoutePalette(current, targetSpec, targetMode, isMobile);
        },
      );
    }
  });

  test('themes login auth footer and shell with WCAG AA contrast in lagoon light @palette-public', async ({
    page,
  }, info) => {
    const isMobile = info.project.name.includes('mobile');
    const lagoon = APPROVED_PALETTES[3];
    await auditPublicPage(
      page,
      '/login',
      async (current) => {
        await seedPublicTheme(current, lagoon.id, 'light');
      },
      async (current) => {
        await assertPublicRoutePalette(current, lagoon, 'light', isMobile);
        const footer = current.locator('.ib-auth-footer');
        await expect(footer).toBeVisible();
        await expectContrastAtLeast(footer, 4.5, 'lagoon light login auth footer');
        await expectAxeColorContrastClean(current, '.ib-auth-shell');
      },
    );
  });

  test('wildcard route picks up stored palette and updates live while open @palette-public', async ({
    page,
  }) => {
    const initial = APPROVED_PALETTES[1];
    const next = APPROVED_PALETTES[3];
    await auditPublicPage(
      page,
      '/this-route-does-not-exist',
      async (current) => {
        await seedPublicTheme(current, initial.id, 'dark');
      },
      async (current) => {
        const shell = current.locator('.not-found-shell');
        const card = current.locator('.not-found-card');
        await expect(card).toBeVisible();
        await expect(current.locator('html')).toHaveAttribute('data-palette', initial.id);
        await expect(current.locator('html')).toHaveAttribute('data-theme', 'dark');
        await expect(shell).toHaveCSS('background-color', hexToCssRgb(initial.dark.canvas));
        await expect(card).toHaveCSS('background-color', hexToCssRgb(initial.dark.surface));

        await switchPaletteViaSiblingTab(current, next.id);
        await expect(current.locator('html')).toHaveAttribute('data-theme', 'dark');
        await expect(shell).toHaveCSS('background-color', hexToCssRgb(next.dark.canvas));
        await expect(card).toHaveCSS('background-color', hexToCssRgb(next.dark.surface));
        await expectContrastAtLeast(card.locator('.not-found-card__title'), 4.5, 'wildcard title');
        await expectAxeColorContrastClean(current, '.not-found-shell');
      },
    );
  });
});

async function seedPublicTheme(
  page: Page,
  paletteId: ApprovedPaletteSpec['id'],
  mode: 'light' | 'dark',
): Promise<void> {
  await page.addInitScript(
    ([palette, theme]) => {
      localStorage.setItem('intelibill.merchant.palette.v1', palette);
      localStorage.setItem('intelibill.theme.v1', theme);
    },
    [paletteId, mode] as const,
  );
}

async function assertLoginDefaultAndSwitchedPalette(
  page: Page,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
  isMobile: boolean,
): Promise<void> {
  if (!isMobile) {
    const visual = page.locator('.ib-auth-visual');
    await expect(visual).toHaveCSS('background-color', 'rgb(20, 23, 29)');
    await expect(visual.locator('.ib-auth-visual__eyebrow')).toHaveCSS('color', 'rgb(244, 162, 130)');
  }

  const trigger = page.locator('.ib-auth-topbar__controls').getByRole('button', { name: 'Appearance' });
  await trigger.click();
  const dialog = page.getByRole('dialog', { name: 'Appearance' });
  await expect(dialog).toBeVisible();
  const modeButton = dialog.getByRole('group', { name: 'Theme' }).getByRole('button', {
    name: mode === 'dark' ? 'Dark' : 'Light',
  });
  await modeButton.click();

  const paletteGroup = dialog.getByRole('group', { name: 'Palette' });
  await expect(paletteGroup).toBeVisible();
  const swatch = paletteGroup.getByRole('button', { name: spec.name, exact: true });
  await swatch.click();
  await expect(swatch).toHaveAttribute('aria-pressed', 'true');
  await expect(dialog.locator('.ib-theme-field__value')).toHaveText(spec.name);
  await expectContrastAtLeast(dialog.locator('.ib-theme-field__value'), 4.5, 'public palette active label');
  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
  await page.mouse.move(0, 0);

  await assertPublicRoutePalette(page, spec, mode, isMobile);

  const langSelect = page.locator('.ib-lang-pick select');
  await langSelect.focus();
  await expect(langSelect).toBeFocused();
  expectCloseRgb(
    (await sampleElementColors(page.locator('.ib-lang-pick'))).borderColor,
    hexToRgb(spec[mode].primary),
    'language select focus border',
  );

  const submitButton = page.locator('button[type="submit"]');
  await expect(submitButton).toHaveCSS('background-color', hexToCssRgb(spec[mode].primary));
  await expect(submitButton).toHaveCSS('color', hexToCssRgb(spec[mode].primaryFg));
  await expectContrastAtLeast(submitButton, 4.5, 'login primary submit');
  await submitButton.click();
  const validationError = page.locator('.ib-auth-field-error').first();
  await expect(validationError).toBeVisible();
  await expectContrastAtLeast(validationError, 4.5, 'login validation ink');
  const footer = page.locator('.ib-auth-footer');
  if (await footer.count()) {
    await expectContrastAtLeast(footer, 4.5, `${spec.id} ${mode} auth footer`);
  }
  await expectAxeColorContrastClean(page, '.ib-auth-shell');
}

async function assertPublicRoutePalette(
  page: Page,
  spec: ApprovedPaletteSpec,
  mode: 'light' | 'dark',
  isMobile: boolean,
): Promise<void> {
  await expect(page.locator('html')).toHaveAttribute('data-palette', spec.id);
  await expect(page.locator('html')).toHaveAttribute('data-theme', mode);
  await expect(page.locator('.ib-auth-shell')).toHaveCSS('background-color', hexToCssRgb(spec[mode].canvas));
  await expect(page.locator('.ib-auth-card')).toHaveCSS('background-color', hexToCssRgb(spec[mode].surface));
  if (!isMobile) {
    const visual = page.locator('.ib-auth-visual');
    if (await visual.count()) {
      await expect(visual).toHaveCSS('background-color', hexToCssRgb(spec[mode].rail));
      await expect(visual.locator('.ib-auth-visual__title')).toHaveCSS('color', hexToCssRgb(spec[mode].ink));
      await expectContrastAtLeast(visual.locator('.ib-auth-visual__eyebrow'), 4.5, 'non-default auth visual eyebrow');
      await expectContrastAtLeast(visual.locator('.ib-auth-visual__meta'), 4.5, 'non-default auth visual meta');
    }
  }
  const footer = page.locator('.ib-auth-footer');
  if (await footer.count()) {
    await expectContrastAtLeast(footer, 4.5, `${spec.id} ${mode} auth footer`);
  }
  await expectAxeColorContrastClean(page, '.ib-auth-shell');
}
