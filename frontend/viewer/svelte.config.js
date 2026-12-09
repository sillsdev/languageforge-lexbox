import {fileURLToPath} from 'url';
import path from 'path';
import {sveltePreprocess} from 'svelte-preprocess';
import {vitePreprocess} from '@sveltejs/vite-plugin-svelte';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const typescriptConfig = path.join(__dirname, 'tsconfig.json');

const appPreprocess = sveltePreprocess({
  typescript: {
    tsconfigFile: typescriptConfig,
  },
});

export default {
  compilerOptions: {
    warningFilter: (warning) => warning.code !== 'element_invalid_self_closing_tag',
  },
  // Consult https://svelte.dev/docs#compile-time-svelte-preprocess
  // for more information about preprocessors
  preprocess: [vitePreprocess(), {
    ...appPreprocess,
    // svelte-preprocess deletes Svelte 5 `:global {...}` blocks, which libraries ship (e.g. all of svelte-sonner's CSS)
    style: (options) => options.filename?.includes('node_modules') ? undefined : appPreprocess.style?.(options),
  }],
};
