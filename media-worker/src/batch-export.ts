import { stat } from "node:fs/promises";
import { createBatchZipParts, type BatchZipAsset, type BatchZipListing, type BatchZipProduct } from "./batch-zip";
import type { ExportPayload } from "./contracts";
import { FinalVideoUnavailableError } from "./failures";

/**
 * The final video the seller approved, as it was rendered: the package carries this file unchanged, never scenes rendered again.
 * `storageVersion` and `thumbnailVersion` are the storage versions of the approved render, from the server-authorized snapshot.
 */
export type ExportVideo = {
  id: string; version: number; storageVersion: string; file: string; thumbnailFile: string; thumbnailVersion: string;
};
export type ExportProduct = {
  id: string; name: string; type: string; images: BatchZipAsset[];
  /** The approved video, or null for a product whose video was rejected at review: it is packaged without one. */
  video: ExportVideo | null; listing?: BatchZipListing | null; guide?: string | null;
};
export type PackageOptions = {
  /** Filled with where the time went, in seconds: `zip` is the time the ZIP took. */
  timings?: Record<string, number>;
};

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/**
 * The approved final video an export names, with the files downloaded for it (`video.mp4` and `thumbnail.png`); null for a
 * product whose video was rejected at review. A video named without its file, or without the storage versions it was approved
 * at, fails the export: it is never made again from its scenes.
 */
export function approvedFinalVideo(payload: ExportPayload, files: ReadonlyMap<string, { file: string }>): ExportVideo | null {
  const manifest = payload.manifest;
  if (manifest.videoId === null) return null;
  if (!payload.videoStorageKey || !payload.videoStorageVersion || !payload.thumbnailStorageKey || !payload.thumbnailStorageVersion)
    throw new FinalVideoUnavailableError(`video ${manifest.videoId} has not been rendered for this export`);
  const video = files.get("video.mp4"), thumbnail = files.get("thumbnail.png");
  if (!video || !thumbnail) throw new FinalVideoUnavailableError(`video ${manifest.videoId} or its thumbnail was not downloaded`);
  return { id: manifest.videoId, version: manifest.version, storageVersion: payload.videoStorageVersion, file: video.file,
    thumbnailFile: thumbnail.file, thumbnailVersion: payload.thumbnailStorageVersion };
}

/** Checks the approved final video is there, at the version that was approved, before anything is packaged. */
async function checkedVideo(video: ExportVideo) {
  if (!UUID.test(video.id) || !Number.isSafeInteger(video.version) || video.version < 1)
    throw new Error("Invalid approved video version");
  if (!video.storageVersion || !video.thumbnailVersion)
    throw new FinalVideoUnavailableError(`video ${video.id} has no storage version to check`);
  for (const file of [video.file, video.thumbnailFile]) {
    const info = file ? await stat(file).catch(() => null) : null;
    if (!info?.isFile() || info.size === 0) throw new FinalVideoUnavailableError(`video ${video.id} has no file`);
  }
  return video;
}

/**
 * Packages each product with the final video already rendered and approved: no scene is rendered again, so no browser runs.
 * Each product's video goes in its own folder, `video/final/video.mp4` beside `video/final/thumbnail.png`.
 */
export async function packageBatchExport(directory: string, products: ExportProduct[], maxPartBytes: number, signal: AbortSignal,
  options: PackageOptions = {}) {
  const output: BatchZipProduct[] = [];
  for (const product of products) {
    signal.throwIfAborted();
    const assets = [...product.images];
    const video = product.video ? await checkedVideo(product.video) : null;
    if (video) {
      assets.push({ path: "video/final/video.mp4", file: video.file, id: video.id, version: video.storageVersion });
      assets.push({ path: "video/final/thumbnail.png", file: video.thumbnailFile, id: video.id, version: video.thumbnailVersion });
    }
    output.push({ id: product.id, name: product.name, type: product.type, assets, listing: product.listing, guide: product.guide,
      video: video ? { id: video.id, version: video.version, storageVersion: video.storageVersion, thumbnailVersion: video.thumbnailVersion } : null });
  }
  const zipStarted = performance.now();
  try { return await createBatchZipParts(directory, output, maxPartBytes, signal); }
  finally {
    if (options.timings) options.timings.zip = Math.round((performance.now() - zipStarted) / 100) / 10;
  }
}
