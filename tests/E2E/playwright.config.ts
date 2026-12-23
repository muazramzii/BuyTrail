import { defineConfig, devices } from '@playwright/test'
import { password, port } from './support/environment'

const web = new URL('../../src/ProcureFlow.Web/dist', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1').replaceAll('%20', ' ')

// One API process serves the built web app and a database of its own, so the suite never touches the development data.
export default defineConfig({
  testDir: './tests',
  fullyParallel: true,
  workers: process.env.CI ? 2 : 3,
  retries: process.env.CI ? 1 : 0,
  timeout: 60_000,
  expect: { timeout: 10_000 },
  reporter: process.env.CI ? [['github'], ['html', { open: 'never' }]] : [['list']],
  use: { baseURL: `http://localhost:${port}`, trace: 'retain-on-failure', locale: 'en-GB', timezoneId: 'Asia/Kuala_Lumpur', actionTimeout: 10_000 },
  // Set E2E_CHANNEL=chrome to run against the installed Chrome, which is often newer than the bundled Chromium.
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'], channel: process.env.E2E_CHANNEL } }],
  webServer: {
    // Release, because an API started for development keeps its Debug files locked.
    command: `${process.env.DOTNET ?? 'dotnet'} run --project ../../src/ProcureFlow.Api --no-launch-profile -c Release ${process.env.CI ? '--no-build' : ''}`,
    url: `http://localhost:${port}/health`,
    timeout: 180_000,
    reuseExistingServer: !process.env.CI,
    env: {
      ASPNETCORE_ENVIRONMENT: 'Development',
      ASPNETCORE_URLS: `http://localhost:${port}`,
      ASPNETCORE_WEBROOT: web,
      AllowedOrigins__0: `http://localhost:${port}`,
      ConnectionStrings__ProcureFlow: process.env.E2E_CONNECTION ?? 'Server=(localdb)\\MSSQLLocalDB;Database=ProcureFlow_E2E;Trusted_Connection=True;TrustServerCertificate=True',
      Seed__DemoPassword: password,
      RateLimits__SignInPerMinute: '300',
    },
  },
})
