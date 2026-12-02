import papi from '@papi/backend';
import type { IWebViewProvider, SavedWebViewDefinition, WebViewDefinition } from '@papi/core';
import type { BrowseWebViewOptions, LexiconWebViewOptions } from 'lexicon';
import { formatReplacementString } from 'platform-bible-utils';
import mainCssStyles from '../styles.css?inline';
import tailwindCssStyles from '../tailwind.css?inline';
import { WebViewType } from '../types/enums';
import { LIGHT_TAB_ICON_URL } from '../utils/tab-icon-urls';
import addWordWindow from './add-word.web-view?inline';
import selectLexiconWindow from './select-lexicon.web-view?inline';
import findRelatedWordsWindow from './find-related-words.web-view?inline';
import findWordWindow from './find-word.web-view?inline';
import mainWindow from './main.web-view?inline';

// Each web view switches to the dark icon itself (useThemedTabIcon).
const iconUrl = LIGHT_TAB_ICON_URL;

/* eslint-disable @typescript-eslint/require-await */

export const mainWebViewProvider: IWebViewProvider = {
  async getWebView(
    savedWebView: SavedWebViewDefinition,
    options: BrowseWebViewOptions,
  ): Promise<WebViewDefinition | undefined> {
    if (savedWebView.webViewType !== String(WebViewType.Main))
      throw new Error(
        `${WebViewType.Main} provider received request to provide a ${savedWebView.webViewType} WebView`,
      );
    return {
      ...savedWebView,
      ...options,
      allowedFrameSources: ['http://localhost:*'],
      content: mainWindow,
      iconUrl,
      styles: mainCssStyles,
      title: '%lexicon_webViewTitle_browseLexicon%',
    };
  },
};

export const addWordWebViewProvider: IWebViewProvider = {
  async getWebView(
    savedWebView: SavedWebViewDefinition,
    options: LexiconWebViewOptions,
  ): Promise<WebViewDefinition | undefined> {
    if (savedWebView.webViewType !== String(WebViewType.AddWord))
      throw new Error(
        `${WebViewType.AddWord} provider received request to provide a ${savedWebView.webViewType} WebView`,
      );
    return {
      ...savedWebView,
      ...options,
      content: addWordWindow,
      iconUrl,
      styles: tailwindCssStyles,
      title: '%lexicon_webViewTitle_addWord%',
    };
  },
};

export const selectLexiconWebViewProvider: IWebViewProvider = {
  async getWebView(
    savedWebView: SavedWebViewDefinition,
    options: LexiconWebViewOptions,
  ): Promise<WebViewDefinition | undefined> {
    if (savedWebView.webViewType !== String(WebViewType.SelectLexicon))
      throw new Error(
        `${WebViewType.SelectLexicon} provider received request to provide a ${savedWebView.webViewType} WebView`,
      );
    // Name the project in the tab when known: a fresh open has it in options, a restore falls back
    // to the persisted title. Only a tab never opened with a project uses the generic label; the
    // panel retitles it once a write prompts for and binds a project.
    const title = options.projectName
      ? formatReplacementString(
          await papi.localization.getLocalizedString({
            localizeKey: '%lexicon_webViewTitle_selectLexiconForProject%',
          }),
          { project: options.projectName },
        )
      : (savedWebView.title ?? '%lexicon_webViewTitle_selectLexicon%');
    return {
      ...savedWebView,
      ...options,
      content: selectLexiconWindow,
      iconUrl,
      styles: tailwindCssStyles,
      title,
    };
  },
};

export const findWordWebViewProvider: IWebViewProvider = {
  async getWebView(
    savedWebView: SavedWebViewDefinition,
    options: LexiconWebViewOptions,
  ): Promise<WebViewDefinition | undefined> {
    if (savedWebView.webViewType !== String(WebViewType.FindWord))
      throw new Error(
        `${WebViewType.FindWord} provider received request to provide a ${savedWebView.webViewType} WebView`,
      );
    return {
      ...savedWebView,
      ...options,
      content: findWordWindow,
      iconUrl,
      styles: tailwindCssStyles,
      title: '%lexicon_webViewTitle_findWord%',
    };
  },
};

export const findRelatedWordsWebViewProvider: IWebViewProvider = {
  async getWebView(
    savedWebView: SavedWebViewDefinition,
    options: LexiconWebViewOptions,
  ): Promise<WebViewDefinition | undefined> {
    if (savedWebView.webViewType !== String(WebViewType.FindRelatedWords))
      throw new Error(
        `${WebViewType.FindRelatedWords} provider received request to provide a ${savedWebView.webViewType} WebView`,
      );
    return {
      ...savedWebView,
      ...options,
      content: findRelatedWordsWindow,
      iconUrl,
      styles: tailwindCssStyles,
      title: '%lexicon_webViewTitle_findRelatedWords%',
    };
  },
};
