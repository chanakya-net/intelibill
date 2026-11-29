import { defineConfig } from '@playwright/test';
import fixture from './playwright.razorpay-checkout.config';

export default defineConfig({ ...fixture, testMatch: /payment-webhooks-status\.spec\.ts$/ });
