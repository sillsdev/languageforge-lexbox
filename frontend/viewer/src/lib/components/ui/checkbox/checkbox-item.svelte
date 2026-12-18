<script lang="ts">
  import {type Checkbox as CheckboxPrimitive, type WithoutChildrenOrChild} from 'bits-ui';
  import Label from '../label/label.svelte';
  import {cn} from '$lib/utils.js';
  import Checkbox from './checkbox.svelte';

  type Props = {
    label?: string;
    /** Muted text after the label, read as the checkbox's description */
    hint?: string;
  } & WithoutChildrenOrChild<CheckboxPrimitive.RootProps>;

  let {
    ref = $bindable(null),
    class: className,
    label,
    hint,
    checked = $bindable(false),
    indeterminate = $bindable(false),
    ...restProps
  }: Props = $props();

  const hintId = $props.id();
</script>

{#snippet control()}
  <Checkbox
    bind:ref
    bind:checked
    bind:indeterminate
    class={cn(hint && 'mt-0.5', className)}
    aria-describedby={hint ? hintId : undefined}
    {...restProps}
  />
{/snippet}

{#if label}
  <Label
    class={cn(
      'flex gap-4 md:gap-2 max-md:py-3',
      hint ? 'items-start' : 'items-center',
      restProps.disabled || 'cursor-pointer',
    )}
  >
    {@render control()}
    {#if hint}
      <!-- Hidden from the label so it isn't part of the name; aria-describedby still reads it -->
      <span class="min-w-0 flex-1 text-sm"
        >{label} <span id={hintId} aria-hidden="true" class="ms-1 text-xs text-muted-foreground">{hint}</span></span
      >
    {:else}
      <span class="min-w-0 flex-1 text-sm truncate">{label}</span>
    {/if}
  </Label>
{:else}
  {@render control()}
{/if}
