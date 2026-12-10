import {FFmpegApi} from './ffmpeg';

export function recordingToFile(blob: Blob): File {
  return new File([blob], `recording-${Date.now()}.${mimeTypeToFileExtension(blob.type)}`, {type: blob.type});
}

function mimeTypeToFileExtension(mimeType: string) {
  if (mimeType.startsWith('audio/')) {
    const baseType = mimeType.split(';')[0];
    switch (baseType) {
      case 'audio/mpeg':
      case 'audio/mp3':
        return 'mp3';
      case 'audio/wav':
      case 'audio/wave':
      case 'audio/x-wav':
        return 'wav';
      case 'audio/ogg':
        return 'ogg';
      case 'audio/webm':
        return 'webm';
      case 'audio/aac':
        return 'aac';
      case 'audio/m4a':
        return 'm4a';
      default:
        return 'audio';
    }
  }
  return 'bin';
}

/** The format the app stores recordings in, as AudioEditor produces it. */
export async function convertToFlac(file: File, signal?: AbortSignal): Promise<File> {
  const ffmpeg = await FFmpegApi.create();
  const abort = signal ?? new AbortController().signal;
  try {
    const input = await ffmpeg.toFFmpegFile(file, abort);
    return await ffmpeg.readFile(await ffmpeg.convertToFlac(input, abort), abort);
  } finally {
    ffmpeg.terminate();
  }
}
