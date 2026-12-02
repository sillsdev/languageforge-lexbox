import type { WebViewProps } from '@papi/core';
import { themes } from '@papi/frontend';
import { useData } from '@papi/frontend/react';
import { useEffect } from 'react';

const LIGHT_TAB_ICON_URL = 'papi-extension://lexicon/assets/fieldworks-lite.svg';
const DARK_TAB_ICON_URL = 'papi-extension://lexicon/assets/fieldworks-lite-reversed.svg';

const DEFAULT_THEME = themes.getCurrentThemeSync();

/** Returns the current theme type and swaps the tab icon to the reversed logo in dark themes. */
export default function useThemedTabIcon(
  updateWebViewDefinition: WebViewProps['updateWebViewDefinition'],
): string | undefined {
  const [theme] = useData(themes.dataProviderName).CurrentTheme(undefined, DEFAULT_THEME);
  const themeType = 'type' in theme ? theme.type : undefined;

  useEffect(() => {
    updateWebViewDefinition({
      iconUrl: themeType === 'dark' ? DARK_TAB_ICON_URL : LIGHT_TAB_ICON_URL,
    });
  }, [themeType, updateWebViewDefinition]);

  return themeType;
}
