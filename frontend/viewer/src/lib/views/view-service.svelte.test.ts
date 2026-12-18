import {describe, expect, it} from 'vitest';
import {hasVisibleFields, objectTemplateAreas} from './view-service.svelte';
import {isCustomView, BUILT_IN_VIEWS, FW_LITE_VIEW, FW_CLASSIC_VIEW, type View, type TypedViewField} from './view-data';
import {ViewService} from './view-service.svelte';
import {ViewBase, type ICustomView} from '$lib/dotnet-types';
import type {CustomViewService} from '$project/data/custom-view-service.svelte';
import type {FieldId} from './entity-config';
import type {ProjectStorage} from '$lib/storage';

// -- Pure utility tests --

describe('hasVisibleFields', () => {
  it('returns true when at least one field is visible', () => {
    const fields: TypedViewField<FieldId>[] = [
      {fieldId: 'a' as FieldId, show: false},
      {fieldId: 'b' as FieldId, show: true},
    ];
    expect(hasVisibleFields(fields)).toBe(true);
  });

  it('returns false when no fields are visible', () => {
    const fields: TypedViewField<FieldId>[] = [
      {fieldId: 'a' as FieldId, show: false},
      {fieldId: 'b' as FieldId, show: false},
    ];
    expect(hasVisibleFields(fields)).toBe(false);
  });

  it('returns false for an empty array', () => {
    expect(hasVisibleFields([])).toBe(false);
  });
});

describe('objectTemplateAreas', () => {
  it('generates grid template areas for visible fields only', () => {
    const fields: TypedViewField<FieldId>[] = [
      {fieldId: 'word' as FieldId, show: true},
      {fieldId: 'hidden' as FieldId, show: false},
      {fieldId: 'gloss', show: true},
    ];
    expect(objectTemplateAreas(fields)).toBe('"word word word" "gloss gloss gloss"');
  });

  it('returns empty string when no fields are visible', () => {
    const fields: TypedViewField<FieldId>[] = [{fieldId: 'a' as FieldId, show: false}];
    expect(objectTemplateAreas(fields)).toBe('');
  });

  it('returns empty string for empty array', () => {
    expect(objectTemplateAreas([])).toBe('');
  });
});

describe('isCustomView', () => {
  it('returns false for built-in views', () => {
    expect(isCustomView(FW_LITE_VIEW)).toBe(false);
    expect(isCustomView(FW_CLASSIC_VIEW)).toBe(false);
  });

  it('returns true when the view is marked as custom', () => {
    const custom = {
      ...FW_LITE_VIEW,
      id: 'custom-1',
      custom: true as const,
    };
    expect(isCustomView(custom)).toBe(true);
  });
});

// -- ViewService tests --

class MockCustomViewService {
  current = $state<ICustomView[]>([]);
  constructor(views: ICustomView[] = []) {
    this.current = views;
  }
}

const mockProjectStorage = {
  currentView: {
    current: undefined,
  }
} as unknown as ProjectStorage;

function createViewService(customViews: ICustomView[] = []): {service: ViewService, mockCustomViewService: MockCustomViewService} {
  const mockCustomViewService = new MockCustomViewService(customViews);
  return {service: new ViewService(mockCustomViewService as unknown as CustomViewService, mockProjectStorage, {persist: false}), mockCustomViewService};
}

describe('ViewService', () => {
  it('defaults to the first built-in view', () => {
    const {service} = createViewService();
    expect(service.currentView.id).toBe(BUILT_IN_VIEWS[0].id);
  });

  it('includes built-in and custom views in the views list', () => {
    const custom: ICustomView = {
      id: 'custom-1',
      name: 'My Custom View',
      base: ViewBase.FwLite,
      entryFields: [{fieldId: 'lexemeForm'}],
      senseFields: [],
      exampleFields: [],
    };
    const {service} = createViewService([custom]);
    expect(service.views.map(v => v.id)).toContain('custom-1');
    expect(service.views.map(v => v.id)).toContain(ViewBase.FwLite);
  });

  it('shows a sense\'s complex forms exactly when the entry\'s are shown', () => {
    function view(id: string, entryFields: string[], senseFields: string[]): ICustomView {
      return {
        id, name: id, base: ViewBase.FwLite, exampleFields: [],
        entryFields: entryFields.map(fieldId => ({fieldId})), senseFields: senseFields.map(fieldId => ({fieldId})),
      };
    }
    // Saved before the sense field existed, and the reverse
    const {service} = createViewService([view('with', ['complexForms'], ['gloss']), view('without', ['lexemeForm'], ['complexForms'])]);
    function shown(fields: TypedViewField<FieldId>[]) {
      return fields.find(f => f.fieldId === 'complexForms')?.show;
    }
    for (const id of ['with', 'without', ...BUILT_IN_VIEWS.map(v => v.id)]) {
      service.selectView(id);
      expect(shown(service.currentView.senseFields), id).toBe(shown(service.currentView.entryFields));
    }
    service.selectView('with');
    expect(shown(service.currentView.senseFields)).toBe(true);
  });

  it('selectView selects a view from the list by ID', () => {
    const {service} = createViewService();
    service.selectView(ViewBase.FieldWorks);
    expect(service.currentView.id).toBe(ViewBase.FieldWorks);
  });

  it('selectView with unknown ID throw', () => {
    const {service} = createViewService();
    expect(() => service.selectView('nonexistent')).toThrow();
  });

  it('overrideView sets a transient synthetic view', () => {
    const {service} = createViewService();
    const syntheticView: View = {
      ...FW_LITE_VIEW,
      name: 'Override',
      entryFields: FW_LITE_VIEW.entryFields.filter(f => f.fieldId === 'lexemeForm'),
      senseFields: [],
      exampleFields: [],
    };

    service.overrideView(syntheticView);
    expect(service.currentView.name).toBe('Override');
    expect(service.currentView.entryFields).toHaveLength(1);
    expect(service.currentView.entryFields[0].fieldId).toBe('lexemeForm');
  });

  it('selectView clears a previous override', () => {
    const {service} = createViewService();
    service.overrideView({...FW_LITE_VIEW, name: 'Override'});
    expect(service.currentView.name).toBe('Override');

    service.selectView(ViewBase.FieldWorks);
    expect(service.currentView.id).toBe(ViewBase.FieldWorks);
    expect(service.currentView.name).toBe('FieldWorks Classic');
  });

  it('rootView reflects the base of the current view', () => {
    const custom: ICustomView = {
      id: 'custom-1',
      name: 'My Custom View',
      base: ViewBase.FwLite,
      entryFields: [{fieldId: 'lexemeForm'}],
      senseFields: [],
      exampleFields: [],
    };
    const {service} = createViewService([custom]);

    service.selectView(ViewBase.FwLite);
    expect(service.rootView.id).toBe(ViewBase.FwLite);

    service.selectView(ViewBase.FieldWorks);
    expect(service.rootView.id).toBe(ViewBase.FieldWorks);

    service.selectView('custom-1');
    expect(service.rootView.id).toBe(ViewBase.FwLite);

  });

  it('deleting the currently selected custom view reverts to the first built-in view', () => {
    const custom: ICustomView = {
      id: 'custom-1',
      name: 'My Custom View',
      base: ViewBase.FieldWorks,
      entryFields: [{fieldId: 'lexemeForm'}],
      senseFields: [],
      exampleFields: [],
    };
    const {service, mockCustomViewService} = createViewService([custom]);
    service.selectView(custom.id);
    expect(service.currentView.id).toBe(custom.id);

    // Simulate deletion by clearing reactive custom views; currentView falls back to views[0]
    mockCustomViewService.current = [];
    expect(service.currentView.id).toBe(BUILT_IN_VIEWS[0].id);
  });
});
