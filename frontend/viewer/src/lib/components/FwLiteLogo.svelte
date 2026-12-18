<script lang="ts" module>
  // A PNG, not the SVG: GPU-rasterised Chromium (Chrome, WebView2, Platform.Bible) smooths SVG edges with only a few
  // shades, which makes the book's slight tilt look jagged at these sizes.
  const files = import.meta.glob<string>('$logos/fieldworks-lite/png/fieldworks-lite-*.png', {
    eager: true,
    import: 'default',
    query: '?url',
  });
  const png = (name: string) => Object.entries(files).find(([path]) => path.endsWith(`/${name}.png`))![1];

  // 1x and 2x only: at 125% and 150% the browser shrinks the 2x file, which stays smooth.
  // Both are the tiny drawing: the drawing follows the size on screen, not the pixel count.
  const sizeClass = {24: 'size-6', 32: 'size-8', 40: 'size-10'} as const;
  type Size = keyof typeof sizeClass;

  function srcset(size: Size, variant: string) {
    return `${png(`fieldworks-lite-${variant}${size}`)} 1x, ${png(`fieldworks-lite-tiny-${variant}${size * 2}`)} 2x`;
  }
</script>

<script lang="ts">
  import {Icon} from '$lib/components/ui/icon';
  import {cn} from '$lib/utils';
  import {mode} from 'mode-watcher';
  import {t} from 'svelte-i18n-lingui';

  const {size = 24, class: className, ...rest}: {size?: Size; class?: string} = $props();
  const variant = $derived(mode.current === 'dark' ? 'reversed-' : '');
</script>

<Icon
  {...rest}
  class={cn(sizeClass[size], className)}
  src={png(`fieldworks-lite-${variant}${size}`)}
  srcset={srcset(size, variant)}
  alt={$t`FieldWorks Lite logo`}
/>
