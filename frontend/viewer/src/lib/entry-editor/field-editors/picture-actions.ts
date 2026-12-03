import type {IMiniLcmJsInvokable} from '$lib/dotnet-types/generated-types/FwLiteShared/Services/IMiniLcmJsInvokable';
import {saveFile} from '$lib/utils/save-file';
import {AppNotification} from '$lib/notifications/notifications';
import {gt} from 'svelte-i18n-lingui';
import {isLosslessImage, isSupportedImageType} from './picture-formats';

export type DownloadPictureResult = {success: true} | {success: false; errorMessage?: string};

export async function downloadPictureFile(api: IMiniLcmJsInvokable, mediaUri: string): Promise<DownloadPictureResult> {
  const file = await api.getFileStream(mediaUri, true);
  if (!file.stream) return {success: false, errorMessage: file.errorMessage ?? undefined};
  const blob = await new Response(await file.stream.stream()).blob();
  await saveFile(blob, file.fileName ?? 'picture');
  return {success: true};
}

/** Converts a picture the server can't take (e.g. HEIC from a camera) to JPEG; notifies and rethrows on failure. */
export async function convertPicture(file: File): Promise<File> {
  if (isSupportedImageType(file)) {
    return file;
  }
  console.debug('Captured image is not a supported type, converting to JPG...', file);
  try {
    const bitmap = await createImageBitmap(file);
    const canvas = new OffscreenCanvas(bitmap.width, bitmap.height);
    const ctx = canvas.getContext('2d');
    if (!ctx) throw new Error('Unable to get canvas context');
    ctx.drawImage(bitmap, 0, 0);
    bitmap.close();
    const blob = await canvas.convertToBlob({type: 'image/jpeg', quality: 0.9});
    const newFile = new File([blob], file.name.replace(/\.[^.]+$/, '.jpg'), {type: 'image/jpeg'});
    console.debug('Converted captured image to JPG:', newFile);
    return newFile;
  } catch (err) {
    console.error('Error converting captured image to JPG:', err);
    AppNotification.display(gt`Unable to convert captured image from ${file.type || file.name || 'unknown'} to a jpeg`, {type: 'error'});
    throw err;
  }
}

/** Matches the backend's MediaFile.MaxFileSize. */
export const MAX_PICTURE_BYTES = 10 * 1024 * 1024;

export function tooBigPictureMessage(file: File): string {
  return isLosslessImage(file)
    ? gt`This picture is too large to upload. Try reducing the resolution and uploading again.`
    : gt`This picture is too large to upload. Try saving it at a lower JPEG quality and uploading again.`;
}
