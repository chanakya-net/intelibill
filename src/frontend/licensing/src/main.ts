import { bootstrapApplication } from '@angular/platform-browser';
import { App } from './app/app';
import { appConfig } from './app/app.config';

// eslint-disable-next-line no-console -- Before Angular bootstraps there is no application error handler.
bootstrapApplication(App, appConfig).catch((error: unknown) => console.error(error));
