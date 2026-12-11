import { mkdir } from 'node:fs/promises';
import { chromium } from 'playwright';

const baseURL = process.env.TRANSIT_TEST_URL ?? 'http://127.0.0.1:4197';
const root = 'docs/screenshots/';
const browser = await chromium.launch();
await mkdir(root, { recursive: true });

async function capture(page, name) {
  await page.evaluate(async () => {
    await document.fonts.ready;
    await Promise.all([...document.images].map((image) => image.decode()));
  });
  await page.screenshot({ path: root + name + '.png', fullPage: true, animations: 'disabled' });
}

try {
  const desktop = await browser.newPage({ baseURL, viewport: { width: 1440, height: 1050 } });
  await desktop.goto('/en');
  await desktop.getByRole('heading', { name: 'Recently found' }).waitFor();
  await capture(desktop, 'public-en');
  await desktop.goto('/en/staff/sign-in');
  await desktop.getByRole('button', { name: 'Explore the staff demo' }).click();
  const queue = desktop.getByRole('region', { name: 'Report queue' });
  await queue.getByRole('link', { name: 'Report 1 · Bags & luggage' }).click();
  await desktop.getByRole('heading', { name: 'Possible matches' }).waitFor();
  await capture(desktop, 'staff-review-en');

  const mobile = await browser.newPage({ baseURL, viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true });
  await mobile.goto('/tr');
  await mobile.getByRole('heading', { name: 'Son bulunanlar' }).waitFor();
  await capture(mobile, 'public-tr-mobile');
} finally {
  await browser.close();
}
