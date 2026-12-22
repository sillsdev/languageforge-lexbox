import { expect, test } from '@playwright/test';
import { LoginPage } from './pages/loginPage';
import { defaultPassword } from './envVars';
import { AdminDashboardPage } from './pages/adminDashboardPage';
import {ProjectPage} from './pages/projectPage';

test('can log in', async ({ page }) => {
  const loginPage = await new LoginPage(page).goto();
  await loginPage.fillForm('admin', defaultPassword);
  await loginPage.submit();
  await new AdminDashboardPage(page).waitFor();
});

test('show error without username', async ({ page }) => {
  const loginPage = await new LoginPage(page).goto();
  await loginPage.fillForm('', defaultPassword);
  await loginPage.submit();
  await loginPage.waitFor();

  await expect(page.getByText('User info missing')).toBeVisible();
});

test('can log in after error', async ({ page }) => {
  const loginPage = await new LoginPage(page).goto();
  expect(defaultPassword).not.toBe('bad');

  // Bad password is bad
  await loginPage.fillForm('admin', 'bad');
  await loginPage.submit();
  await loginPage.waitFor();

  await expect(page.getByText('The account information you entered is incorrect')).toBeVisible();

  // Correct password still works
  await loginPage.fillForm('admin', defaultPassword);
  await loginPage.submit();
  await new AdminDashboardPage(page).waitFor();
});

test('after login user is sent to original page', async ({ page }) => {
  const projectPage = await new ProjectPage(page, 'Sena 3', 'sena-3').goto({expectRedirect: true});
  const loginPage = await new LoginPage(page).waitFor();
  await loginPage.fillForm('admin', defaultPassword);
  await loginPage.submit();//should redirect user to project page
  await projectPage.waitFor();
});

test('signed-in user opening the login page is sent to the return url', async ({ page }) => {
  await LoginPage.loginAsAdmin(page);
  await page.goto(`/login?ReturnUrl=${encodeURIComponent('/project/sena-3')}`);
  await new ProjectPage(page, 'Sena 3', 'sena-3').waitFor();
});

test('signed-in user with an external return url is sent home', async ({ page }) => {
  await LoginPage.loginAsAdmin(page);
  await page.goto(`/login?ReturnUrl=${encodeURIComponent('//example.com')}`);
  await new AdminDashboardPage(page).waitFor();
});

test('signed-in user with an oauth return url can log in again', async ({ page }) => {
  await LoginPage.loginAsAdmin(page);
  await page.goto(`/login?ReturnUrl=${encodeURIComponent('/api/oauth/open-id-auth?client_id=x')}`);
  await new LoginPage(page).waitFor();
});
