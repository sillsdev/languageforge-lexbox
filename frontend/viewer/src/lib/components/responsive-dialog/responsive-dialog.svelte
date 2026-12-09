<script lang="ts">
  import {IsMobile} from '$lib/hooks/is-mobile.svelte';
  import * as Dialog from '$lib/components/ui/dialog';
  import * as Drawer from '$lib/components/ui/drawer';
  import {buttonVariants} from '$lib/components/ui/button';
  import type {PopoverTriggerProps, WithChildren, WithoutChildren} from 'bits-ui';
  import {Icon} from '../ui/icon';
  import type {ComponentProps} from 'svelte';
  import {cn} from '$lib/utils';
  import {useBackHandler} from '$lib/utils/back-handler.svelte';

  type TriggerSnippet = PopoverTriggerProps['child'];
  type ContentProps = WithoutChildren<ComponentProps<typeof Dialog.Content>>;
  type Props = ComponentProps<typeof Drawer.Root> & {
    open?: boolean;
    title: string;
    /** For content that already says what it is: the title stays for screen readers, but takes no space in the drawer */
    hideTitleOnMobile?: boolean;
    /** For content that shows its own heading in the title's place: the title stays for screen readers */
    hideTitle?: boolean;
    trigger?: TriggerSnippet;
    contentProps?: ContentProps;
  };

  let {
    open = $bindable(false),
    children,
    title,
    hideTitleOnMobile = false,
    hideTitle = false,
    trigger,
    contentProps,
    ...rest
  }: WithChildren<Props> = $props();

  // Decided when it opens: swapping the dialog and the drawer while open would put it on top of anything it has opened since
  let mobile = $state(IsMobile.value);
  $effect.pre(() => {
    if (!open) mobile = IsMobile.value;
  });
  // The drawer has a Back handler, the dialog doesn't: give it one while it stays open on a narrowed screen
  useBackHandler({
    addToStack: () => open && !mobile && IsMobile.value && !rest.disableBackHandler,
    onBack: () => (open = false),
    key: 'responsive-dialog',
  });
</script>

{#if !mobile}
  <Dialog.Root bind:open {...rest}>
    {#if trigger}<Dialog.Trigger child={trigger} />{/if}
    <Dialog.Content {...contentProps} class={cn('min-h-auto', contentProps?.class)}>
      <Dialog.Header class={cn(hideTitle && 'sr-only')}>
        <Dialog.Title>{title}</Dialog.Title>
      </Dialog.Header>
      {@render children?.()}
    </Dialog.Content>
  </Dialog.Root>
{:else}
  <Drawer.Root bind:open {...rest}>
    {#if trigger}<Drawer.Trigger child={trigger} />{/if}
    <Drawer.Content {...contentProps} class={cn(contentProps?.class, 'max-w-none')}>
      <Drawer.Close class={buttonVariants({variant: 'ghost', size: 'icon', class: 'absolute top-4 right-4 z-10'})}>
        <Icon icon="i-mdi-close" />
      </Drawer.Close>
      <div class="mx-auto w-full p-4 overflow-auto overscroll-contain">
        <Drawer.Header class={cn((hideTitleOnMobile || hideTitle) && 'sr-only')}>
          <Drawer.Title>{title}</Drawer.Title>
        </Drawer.Header>
        {@render children?.()}
      </div>
    </Drawer.Content>
  </Drawer.Root>
{/if}
