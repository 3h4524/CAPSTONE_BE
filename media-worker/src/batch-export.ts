import { stat } from "node:fs/promises";
import { join } from "node:path";
import { createBatchZipParts, type BatchZipAsset, type BatchZipListing, type BatchZipProduct, type BatchZipScene } from "./batch-zip";
import type { ExportPayload, Storyboard } from "./contracts";
import { FinalVideoUnavailableError } from "./failures";
import { cutFinalVideoScenes } from "./scene-cuts";

/**
 * The final video the seller approved, as it was rendered: the package carries this file unchanged, never scenes rendered again.
 * `storageVersion` and `thumbnailVersion` are the storage versions of the approved render, from the server-authorized snapshot.
 */
export type ExportVideo = {
  id: string; version: number; storageVersion: string; file: string; thumbnailFile: string; thumbnailVersion: string;
  storyboard?: Storyboard | null;
};
export type ExportProduct = {
  id: string; name: string; type: string; images: BatchZipAsset[];
  /** The approved video, or null for a product whose video was rejected at review: it is packaged without one. */
  video: ExportVideo | null; listing?: BatchZipListing | null; guide?: string | null;
};
export type PackageOptions = {
  /** Filled with where the time went, in seconds: scene cuts (when available) and ZIP packaging. */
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
  if (payload.storyboard && payload.storyboard.fingerprint !== manifest.fingerprint)
    throw new FinalVideoUnavailableError(`video ${manifest.videoId} has a different saved timeline`);
  return { id: manifest.videoId, version: manifest.version, storageVersion: payload.videoStorageVersion, file: video.file,
    thumbnailFile: thumbnail.file, thumbnailVersion: payload.thumbnailStorageVersion,
    ...(payload.storyboard ? { storyboard: payload.storyboard } : {}) };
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
 * Each product keeps its final file and thumbnail, plus silent scene clips cut from its clean timeline ranges.
 */
export async function packageBatchExport(directory: string, products: ExportProduct[], maxPartBytes: number, signal: AbortSignal,
  options: PackageOptions = {}) {
  const output: BatchZipProduct[] = [];
  for (const product of products) {
    signal.throwIfAborted();
    const assets = [...product.images];
    const video = product.video ? await checkedVideo(product.video) : null;
    const sceneFiles: BatchZipScene[] = [];
    const warnings: string[] = [];
    if (video) {
      assets.push({ path: "video/final/video.mp4", file: video.file, id: video.id, version: video.storageVersion });
      assets.push({ path: "video/final/thumbnail.png", file: video.thumbnailFile, id: video.id, version: video.thumbnailVersion });
      if (video.storyboard) {
        const cutStarted = performance.now();
        try {
          const clips = await cutFinalVideoScenes(video.file, video.storyboard, join(directory, `scenes-${video.id}`), signal);
          for (const { file, ...cut } of clips) {
            const path = `video/scenes/v${String(video.version).padStart(3, "0")}/scene-${String(cut.sceneOrder + 1).padStart(2, "0")}.mp4`;
            assets.push({ path, file, id: video.id, version: video.storageVersion });
            sceneFiles.push({ path, ...cut });
          }
        } finally {
          if (options.timings) options.timings.cut = (options.timings.cut ?? 0) + Math.round((performance.now() - cutStarted) / 100) / 10;
        }
      } else warnings.push("Scene clips are unavailable because the approved video has no matching saved timeline.");
    }
    output.push({ id: product.id, name: product.name, type: product.type, assets, listing: product.listing, guide: product.guide,
      warnings, video: video ? { id: video.id, version: video.version, storageVersion: video.storageVersion, thumbnailVersion: video.thumbnailVersion,
        scenes: sceneFiles } : null });
  }
  const zipStarted = performance.now();
  try { return await createBatchZipParts(directory, output, maxPartBytes, signal); }
  finally {
    if (options.timings) options.timings.zip = Math.round((performance.now() - zipStarted) / 100) / 10;
  }
}
