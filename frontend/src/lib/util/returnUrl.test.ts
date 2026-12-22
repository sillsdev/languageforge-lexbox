import {describe, expect, test} from 'vitest';
import {isApiUrl, parseReturnUrl} from './returnUrl';

const origin = 'https://lexbox.test';

describe('parseReturnUrl', () => {
  test.each([
    ['/project/my-project', '/project/my-project'],
    ['/project/my-project?tab=a&b=%2F%2Fc', '/project/my-project?tab=a&b=%2F%2Fc'],
    ['/project/my-project#history', '/project/my-project'],
    [`${origin}/project/my-project`, '/project/my-project'],
    ['/login-help', '/login-help'],
    ['/project/caf%C3%A9', '/project/caf%C3%A9'],
    ['/api/oauth/open-id-auth?client_id=x&redirect_uri=http%3A%2F%2Flocalhost', '/api/oauth/open-id-auth?client_id=x&redirect_uri=http%3A%2F%2Flocalhost'],
  ])('accepts %s', (value, expected) => {
    expect(parseReturnUrl(value, origin)).toBe(expected);
  });

  test.each([
    null,
    '',
    'https://evil.test/project/my-project',
    'http://lexbox.test/project/my-project',
    'https://lexbox.test@evil.test/',
    'https://lexbox.test.evil.test/',
    'https://',
    '//evil.test',
    '///evil.test',
    '\\\\evil.test',
    '/\\evil.test',
    '/\t/evil.test',
    ' //evil.test',
    'javascript:alert(1)',
    'data:text/html,x',
    `blob:${origin}/x`,
    '/project/%zz',
  ])('rejects %j', (value) => {
    expect(parseReturnUrl(value, origin)).toBe('');
  });

  test.each([
    '/.//evil.test',
    '/project/..//evil.test',
    '/%2e//evil.test',
    '/.\\/evil.test',
    `${origin}//evil.test`,
  ])('rejects %j, which is same-origin but has a pathname starting with //', (value) => {
    expect(new URL(value, origin).origin).toBe(origin);
    expect(parseReturnUrl(value, origin)).toBe('');
  });

  test.each([
    '/login',
    '/login/',
    '/login?ReturnUrl=%2Flogin',
    '/project/../login',
    '/logout',
    '/%6cogout',
  ])('rejects %s, which leads back to the login page', (value) => {
    expect(parseReturnUrl(value, origin)).toBe('');
  });
});

test('isApiUrl only matches backend api paths', () => {
  expect(isApiUrl('/api/oauth/open-id-auth?client_id=x')).toBe(true);
  expect(isApiUrl('/project/api')).toBe(false);
  expect(isApiUrl('')).toBe(false);
});
