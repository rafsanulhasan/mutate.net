import { bootstrapApplication } from '@angular/platform-browser';
import { appConfig } from './app/app.config';
import { LendingPage } from './app/lending-page';

bootstrapApplication(LendingPage, appConfig).catch((error: unknown) => console.error(error));
