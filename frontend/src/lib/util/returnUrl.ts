/** Returns a path that's safe to redirect to (pathname + search), or an empty string. */
export function parseReturnUrl(value: string | null, origin: string): string {
  if (!value) return '';
  let url: URL;
  try {
    url = new URL(value, origin);
  } catch {
    return '';
  }
  if (url.origin !== origin) return '';
  // a same-origin url like `/.//evil.com` has the pathname `//evil.com`, which would redirect to another host
  if (!url.pathname.startsWith('/') || url.pathname.startsWith('//')) return '';
  if (/^\/(login|logout)(\/|$)/.test(url.pathname)) return '';
  return url.pathname + url.search;
}

export function isApiUrl(path: string): boolean {
  return path.startsWith('/api/');
}
