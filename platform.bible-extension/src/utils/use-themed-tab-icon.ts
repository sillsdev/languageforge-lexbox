import type { WebViewProps } from '@papi/core';
import { themes } from '@papi/frontend';
import { useData } from '@papi/frontend/react';
import { useEffect } from 'react';
import { DARK_TAB_ICON_URL, LIGHT_TAB_ICON_URL } from './tab-icon-urls';

const DEFAULT_THEME = themes.getCurrentThemeSync();

/** Keeps the tab icon matched to the current theme. Returns the theme's type (light or dark). */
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
