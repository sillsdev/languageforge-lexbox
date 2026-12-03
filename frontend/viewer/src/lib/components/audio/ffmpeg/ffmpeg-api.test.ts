import {describe, expect, it, vi} from 'vitest';
import {FFmpegApi} from './ffmpeg-api';

const {terminate, fakeFFmpeg} = vi.hoisted(() => {
  const terminate = vi.fn();
  class FakeFFmpeg {
    loaded = false;
    on() {}
    load() {
      this.loaded = true;
      return Promise.resolve(true);
    }
    terminate() {
      this.loaded = false;
      terminate();
    }
  }
  return {terminate, fakeFFmpeg: FakeFFmpeg};
});
vi.mock('@ffmpeg/ffmpeg', () => ({['FFmpeg']: fakeFFmpeg}));

describe('FFmpegApi', () => {
  it('terminates the shared worker only once every holder has let go', async () => {
    const editor = await FFmpegApi.create();
    const plugin = await FFmpegApi.create();
    plugin.terminate();
    plugin.terminate();
    expect(terminate).not.toHaveBeenCalled();
    editor.terminate();
    expect(terminate).toHaveBeenCalledTimes(1);
  });
});
