import {locale} from 'svelte-i18n-lingui';

// Without a locale, Intl formatting falls back to the machine's regional format and English expectations fail.
locale.set('en', {});
