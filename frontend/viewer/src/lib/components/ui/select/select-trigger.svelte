<script lang="ts">
  import {cn, type WithoutChild} from '$lib/utils.js';
  import {mergeProps, Select as SelectPrimitive} from 'bits-ui';
  import {Icon} from '../icon';
  import type {IconClass} from '$lib/icon-class';
  import XButton from '../button/x-button.svelte';
  import type {ComponentProps} from 'svelte';
  import {DONE_LABEL, OPEN_CHEVRON, OPEN_TRIGGER} from './select-list';
  import {t} from 'svelte-i18n-lingui';

  let {
    ref = $bindable(null),
    class: className,
    children,
    size = 'default',
    downIcon = 'i-mdi-chevron-down',
    onClear,
    multiple = false,
    style: styleProps,
    ...restProps
  }: WithoutChild<SelectPrimitive.TriggerProps> & {
    size?: 'sm' | 'default';
    downIcon?: IconClass | null;
    onClear?: ComponentProps<typeof XButton>['onclick'];
    /** The list stays open after a pick, so the open trigger says how to finish */
    multiple?: boolean;
  } = $props();

  // turn style into a normal html format
  const style = $derived(mergeProps({style: styleProps}).style);
</script>

<div class={cn('relative group w-full', className)} {style}>
  <SelectPrimitive.Trigger
    bind:ref
    data-slot="select-trigger"
    data-size={size}
    class={cn(
      "border-input data-placeholder:text-muted-foreground [&>[class*='i-mdi-']:not([class*='text-'])]:text-muted-foreground focus-visible:border-ring focus-visible:ring-ring/50 aria-invalid:ring-destructive/20 dark:aria-invalid:ring-destructive/40 aria-invalid:border-destructive dark:bg-input/30 dark:hover:bg-input/50 flex w-full items-center justify-between gap-2 rounded-md border bg-transparent px-3 py-2 text-sm whitespace-nowrap shadow-xs transition-[color,box-shadow] outline-none select-none focus-visible:ring-[3px] disabled:cursor-not-allowed disabled:opacity-50 data-[size=default]:h-10 data-[size=sm]:h-9 *:data-[slot=select-value]:line-clamp-1 *:data-[slot=select-value]:flex *:data-[slot=select-value]:items-center *:data-[slot=select-value]:gap-2 **:[[class*='i-mdi-']]:pointer-events-none *:[[class*='i-mdi-']]:shrink-0 [&_[class*='i-mdi-']:not([class*='size-'])]:size-4",
      // matches the Button 'outline' variant
      'hover:bg-accent hover:text-accent-foreground',
      'text-start',
      'x-ellipsis mr-4',
      OPEN_TRIGGER,
      multiple &&
        'aria-expanded:bg-primary/10 aria-expanded:hover:bg-primary/20 aria-expanded:pe-20 dark:aria-expanded:bg-primary/15 dark:aria-expanded:hover:bg-primary/25',
    )}
    {...restProps}
  >
    {@render children?.()}
  </SelectPrimitive.Trigger>
  <div class="absolute right-0 top-1/2 -translate-y-1/2 flex items-center gap-0.5 pointer-events-none">
    {#if onClear && !restProps.disabled}
      <XButton class="pointer-events-auto group-has-data-placeholder:hidden" onclick={onClear} />
    {/if}
    {#if multiple}
      <span aria-hidden="true" class={cn('mr-2 hidden text-sm group-has-aria-expanded:flex', DONE_LABEL)}>
        {$t`Done`}<Icon icon="i-mdi-chevron-up" class="size-5" />
      </span>
    {/if}
    {#if downIcon}
      <Icon
        icon={downIcon}
        class={cn(
          'mr-2 size-5 shrink-0 opacity-50',
          multiple && 'group-has-aria-expanded:hidden',
          downIcon === 'i-mdi-chevron-down' && [OPEN_CHEVRON, 'group-has-aria-expanded:rotate-180'],
        )}
      />
    {/if}
  </div>
</div>
