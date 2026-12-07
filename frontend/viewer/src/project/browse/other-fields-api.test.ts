import {describe, expect, it, vi} from 'vitest';

import type {IMiniLcmJsInvokable} from '$lib/dotnet-types/generated-types/FwLiteShared/Services/IMiniLcmJsInvokable';
import {otherFieldsApi} from './other-fields-api';

function apiWith(methods: Partial<IMiniLcmJsInvokable>): IMiniLcmJsInvokable {
  return methods as IMiniLcmJsInvokable;
}

describe('otherFieldsApi', () => {
  it('asks again when the backend stopped the query for another read', async () => {
    const countOtherFields = vi.fn<IMiniLcmJsInvokable['countOtherFields']>()
      .mockResolvedValueOnce(undefined).mockResolvedValueOnce(undefined).mockResolvedValueOnce(12);
    const api = otherFieldsApi(apiWith({countOtherFields}), () => 'water');

    await expect(api.countEntries('water', undefined)).resolves.toBe(12);
    expect(countOtherFields).toHaveBeenCalledTimes(3);
  });

  it('gives up once the search has moved on', async () => {
    const countOtherFields = vi.fn<IMiniLcmJsInvokable['countOtherFields']>().mockResolvedValue(undefined);
    const api = otherFieldsApi(apiWith({countOtherFields}), () => 'waterfall');

    await expect(api.countEntries('water', undefined)).rejects.toThrow('The search moved on');
    expect(countOtherFields).toHaveBeenCalledTimes(1);
  });

  it('returns the page the backend answers with', async () => {
    const searchOtherFields = vi.fn<IMiniLcmJsInvokable['searchOtherFields']>().mockResolvedValue([]);
    const api = otherFieldsApi(apiWith({searchOtherFields}), () => 'water');

    await expect(api.searchEntries('water', undefined)).resolves.toEqual([]);
    expect(searchOtherFields).toHaveBeenCalledWith('water', undefined);
  });

  it('passes every other call through', async () => {
    const getEntry = vi.fn<IMiniLcmJsInvokable['getEntry']>().mockResolvedValue(undefined);
    const api = otherFieldsApi(apiWith({getEntry}), () => 'water');

    await api.getEntry('id');
    expect(getEntry).toHaveBeenCalledWith('id');
  });
});
