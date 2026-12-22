import {isApiUrl, parseReturnUrl} from '$lib/util/returnUrl';
import { isAuthn } from '$lib/user';
import { redirect } from '@sveltejs/kit';
import type { PageServerLoad } from './$types';

export const load = (({ cookies, url }) => {
  if (!isAuthn(cookies)) return;
  const returnUrl = parseReturnUrl(url.searchParams.get('ReturnUrl'), url.origin);
  // The api only sends users here when it wants a new login (e.g. it rejected a cookie isAuthn accepts, or OAuth max_age).
  // Sending them straight back would loop, so let them log in.
  if (isApiUrl(returnUrl)) return;
  redirect(307, returnUrl || '/home');
}) satisfies PageServerLoad
