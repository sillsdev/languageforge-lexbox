import type { BrowseWebViewProps } from 'lexicon';
import { useRef } from 'react';
import useThemedTabIcon from '../utils/use-themed-tab-icon';

globalThis.webViewComponent = function LexiconMainWindow({
  updateWebViewDefinition,
  url,
}: BrowseWebViewProps) {
  // eslint-disable-next-line no-null/no-null
  const iframe = useRef<HTMLIFrameElement | null>(null);
  const themeType = useThemedTabIcon(updateWebViewDefinition);

  return url ? (
    <iframe ref={iframe} src={url} style={{ colorScheme: themeType }} title="Lexicon" />
  ) : (
    <p>Loading...</p>
  );
};
