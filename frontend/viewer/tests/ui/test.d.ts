import type {IMiniLcmJsInvokable} from '$lib/dotnet-types/generated-types/FwLiteShared/Services/IMiniLcmJsInvokable';
import type {UserProjectRole} from '$lib/dotnet-types/generated-types/LcmCrdt/UserProjectRole';
import type {ICustomView} from '$lib/dotnet-types/generated-types/MiniLcm/Models/ICustomView';

export { }; // for some reason this is required in order to make global changes

declare global {
  interface Window {
    // eslint-disable-next-line @typescript-eslint/naming-convention
    __PLAYWRIGHT_UTILS__: {
      demoApi: IMiniLcmJsInvokable;
      /** Toggle demo write feature and refetch project features. */
      setWrite: (write: boolean) => Promise<void>;
      setHasHardwareKeyboard: (value: boolean) => void;
      /** Create a custom view and refresh the app's list of views. */
      addCustomView: (customView: ICustomView) => Promise<ICustomView>;
      /** Change a custom view, as another device syncing an edit of it would. */
      updateCustomView: (customView: ICustomView) => Promise<ICustomView>;
      /** Gives the demo project data with this role (by default it has none, which counts as a manager). */
      setProjectRole: (role: UserProjectRole) => void;
    };
  }
}
