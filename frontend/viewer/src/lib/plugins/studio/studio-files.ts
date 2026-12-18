import {fileNameSlug} from '$project/data/plugin-service.svelte';
import {saveFile} from '$lib/utils/save-file';

// A download rather than the clipboard: some AI chats cut a long paste short (the prompt is
// ~20 KB, more with the plugin's code), while an attached file gets through whole.
export function downloadPrompt(prompt: string, pluginName: string): Promise<void> {
  return saveFile(new Blob([prompt], {type: 'text/markdown'}), `${fileNameSlug(pluginName)}-prompt.md`);
}

export function downloadPluginHtml(html: string, pluginName: string): Promise<void> {
  return saveFile(new Blob([html], {type: 'text/html'}), `${fileNameSlug(pluginName)}.html`);
}
