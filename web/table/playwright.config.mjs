import { defineConfig, devices } from "@playwright/test";

export default defineConfig({
  testDir: "test",
  testMatch: "*.e2e.mjs",
  workers: 2,
  reporter: "list",
  projects: [
    { name: "ipad", use: { ...devices["iPad Pro 11 landscape"], ...(process.env.CI ? {} : { defaultBrowserType: "chromium", browserName: "chromium" }) } },
    { name: "phone", use: { ...devices["iPhone 13"], ...(process.env.CI ? {} : { defaultBrowserType: "chromium", browserName: "chromium" }) } },
    { name: "chromium", use: { ...devices["Desktop Chrome"] } },
  ],
});
