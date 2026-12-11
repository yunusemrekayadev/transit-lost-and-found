import AxeBuilder from '@axe-core/playwright';
import { expect, test } from '@playwright/test';

function istanbulToday() {
  const parts = new Intl.DateTimeFormat('en-CA', {
    timeZone: 'Europe/Istanbul', year: 'numeric', month: '2-digit', day: '2-digit',
  }).formatToParts(new Date());
  const date = Object.fromEntries(parts.map(({ type, value }) => [type, value]));
  return [date.year, date.month, date.day].join('-');
}

test('public board supports keyboard access, filtering and accessibility checks', async ({ page }) => {
  await page.goto('/en');
  await expect(page.getByRole('heading', { name: 'Lost something in transit?' })).toBeVisible();
  await page.keyboard.press('Tab');
  await expect(page.getByRole('link', { name: 'Skip to main content' })).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(page.getByRole('main')).toBeFocused();
  await expect(page).toHaveURL(/\/en#main$/);
  const result = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa']).analyze();
  expect(result.violations).toEqual([]);

  await page.getByLabel('Category', { exact: true }).selectOption('electronics');
  await page.getByRole('button', { name: 'Apply filters' }).click();
  await expect(page).toHaveURL(/category=electronics/);
  await expect(page.getByRole('heading', { name: 'Electronics', exact: true })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Bags & luggage' })).toHaveCount(0);
  await expect(page.getByText('ivory case', { exact: false })).toHaveCount(0);
});

test('mobile language switch preserves filters and staff routes require a session', async ({ page, request }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/en?category=electronics');
  await page.getByRole('link', { name: 'TR (Türkçe)' }).click();
  await expect(page).toHaveURL(/\/tr\?category=electronics$/);
  await expect(page.locator('html')).toHaveAttribute('lang', 'tr');
  await expect(page.getByRole('heading', { name: 'Elektronik', exact: true })).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(390);

  const privateResponse = await request.get('/tr/staff/reports/1', { maxRedirects: 0 });
  expect(privateResponse.status()).toBe(302);
  expect(privateResponse.headers().location).toBe('/tr/staff/sign-in');
  expect(await privateResponse.text()).not.toContain('traveler@example.test');

  const noToken = await request.post('/tr/session/sign-in', { form: { demo: 'yes' }, maxRedirects: 0 });
  expect(noToken.status()).toBe(400);
});

test('traveler report is matched privately and its approval can be tracked', async ({ browser, baseURL }) => {
  const publicPage = await browser.newPage({ baseURL });
  const staff = await browser.newPage({ baseURL });
  const unique = Date.now().toString();
  const date = istanbulToday();
  const travelerEmail = 'traveler-' + unique + '@example.test';
  const description = 'Private marker ' + unique + ': two faded stars and a red base.';
  try {
    await publicPage.goto('/en/report');
    await publicPage.getByLabel('Category').selectOption('other');
    await publicPage.getByLabel('Station').selectOption('yenikapi');
    await publicPage.getByLabel('Date lost').fill(date);
    await publicPage.getByLabel('Email address').fill(travelerEmail);
    await publicPage.getByLabel('Identifying details').fill(description);
    await publicPage.getByRole('button', { name: 'Submit report' }).click();
    await expect(publicPage.getByRole('heading', { name: 'Report received' })).toBeVisible();
    const code = await publicPage.getByTestId('tracking-code').innerText();
    expect(code).toMatch(/^[A-F0-9]{32}$/);

    await staff.goto('/en/staff/sign-in');
    await staff.getByLabel('Email address').fill(process.env.STAFF_EMAIL ?? 'staff@example.test');
    await staff.getByLabel('Password').fill(process.env.STAFF_PASSWORD ?? '');
    await staff.getByRole('button', { name: 'Staff sign in', exact: true }).click();
    await expect(staff.getByRole('heading', { name: 'Report queue' })).toBeVisible();
    await staff.getByRole('link', { name: 'Log found item' }).click();
    await staff.getByLabel('Category').selectOption('other');
    await staff.getByLabel('Station').selectOption('yenikapi');
    await staff.getByLabel('Found date').fill(date);
    await staff.getByLabel('Identifying details').fill(description);
    await staff.getByRole('button', { name: 'Save found item' }).click();
    await expect(staff.getByRole('status')).toHaveText('Found item saved.');
    const queue = staff.getByRole('region', { name: 'Report queue' });
    await queue.getByRole('link', { name: /Report \d+ · Other items/ }).first().click();
    await expect(staff.getByText(travelerEmail, { exact: true })).toBeVisible();
    await expect(staff.getByRole('region', { name: 'Possible matches' }).getByText(description, { exact: true })).toBeVisible();
    const item = staff.getByLabel('Found item to approve');
    const ids = await item.locator('option').evaluateAll(options => options.map(option => option.value).filter(Boolean));
    await item.selectOption(ids.at(-1));
    await staff.getByLabel('Decision note').fill('Verified the owner’s private distinguishing features.');
    await staff.getByRole('button', { name: 'Approve claim' }).click();
    await expect(staff.getByRole('status')).toHaveText('Decision recorded.');
    await expect(staff.getByRole('region', { name: 'Decision history' }).getByText('Verified the owner’s private distinguishing features.')).toBeVisible();

    await publicPage.goto('/en/track');
    await publicPage.getByLabel('Tracking code').fill(code);
    await publicPage.getByRole('button', { name: 'Check status' }).click();
    await expect(publicPage.getByRole('region', { name: 'Report status' }).getByText('Claim approved')).toBeVisible();
    await expect(publicPage.getByText(travelerEmail)).toHaveCount(0);
    await expect(publicPage.getByText(description)).toHaveCount(0);
  } finally {
    await Promise.all([publicPage.close(), staff.close()]);
  }
});
