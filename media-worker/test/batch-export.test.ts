import assert from "node:assert/strict";
import { test } from "node:test";
import { mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { approvedFinalVideo, packageBatchExport, type ExportProduct, type ExportVideo } from "../src/batch-export";
import { createBatchZipParts } from "../src/batch-zip";
import type { ExportPayload } from "../src/contracts";
import { FinalVideoUnavailableError, failureCode } from "../src/failures";
import { fixtureImage } from "./fixture";

const ids = ["fdc00975-356a-4340-857f-a1fa2c273241", "51200975-356a-4340-857f-a1fa2c273241",
  "6e2a0975-356a-4340-857f-a1fa2c273241", "7c3b0975-356a-4340-857f-a1fa2c273241"];
const videoIds = ["0a1b0975-356a-4340-857f-a1fa2c273241", "1b2c0975-356a-4340-857f-a1fa2c273241",
  "2c3d0975-356a-4340-857f-a1fa2c273241", "3d4e0975-356a-4340-857f-a1fa2c273241"];

/** The entries of a stored (not deflated) ZIP, read from its central directory. */
function entries(zip: Buffer) {
  const result = new Map<string, Buffer>();
  for (let i = 0; i < zip.length - 46; i++) {
    if (zip.readUInt32LE(i) !== 0x02014b50) continue;
    const name = zip.subarray(i + 46, i + 46 + zip.readUInt16LE(i + 28)).toString();
    const local = zip.readUInt32LE(i + 42);
    const start = local + 30 + zip.readUInt16LE(local + 26) + zip.readUInt16LE(local + 28);
    result.set(name, zip.subarray(start, start + zip.readUInt32LE(i + 20)));
  }
  return result;
}

async function withDirectory(run: (directory: string) => Promise<void>) {
  const directory = await mkdtemp(join(tmpdir(), "apcs-batch-export-"));
  try { await run(directory); } finally { await rm(directory, { recursive: true, force: true }); }
}

/** A product with a design, a mock-up, its listing and, unless `video` is false, its own approved final video. */
async function product(directory: string, index: number, video = true): Promise<ExportProduct> {
  const image = join(directory, `image-${index}.png`);
  await writeFile(image, fixtureImage(index));
  let approved: ExportVideo | null = null;
  if (video) {
    const file = join(directory, `video-${index}.mp4`), thumbnail = join(directory, `thumbnail-${index}.png`);
    await writeFile(file, `final video of product ${index}`);
    await writeFile(thumbnail, `thumbnail of product ${index}`);
    approved = { id: videoIds[index]!, version: index + 2, storageVersion: `17000000${index}`, file, thumbnailFile: thumbnail, thumbnailVersion: `18000000${index}` };
  }
  return { id: ids[index]!, name: `Tee ${index}`, type: "tshirt", video: approved,
    images: [{ id: "mockup-1", file: image, path: "mockup/mockup-01.png" }, { id: "design-1", file: image, path: "design/design-01.png" }],
    listing: { title: `Tee ${index}`, description: "Text", tags: ["tee"], version: 1 } };
}

const package_ = async (directory: string, products: ExportProduct[], timings?: Record<string, number>) => {
  const parts = await packageBatchExport(directory, products, 64 * 1024 * 1024, AbortSignal.timeout(10_000), { timings });
  assert.equal(parts.length, 1);
  return entries(await readFile(parts[0]!));
};

test("export of one product packages its approved final video as it is, beside its design, mock-up and listing", async () => {
  await withDirectory(async directory => {
    const item = await product(directory, 0);
    const timings: Record<string, number> = {};
    const files = await package_(directory, [item], timings);
    const root = `Tee-0__${ids[0]}`;
    for (const name of ["design/design-01.png", "mockup/mockup-01.png", "listing/listing.json", "video/final/video.mp4",
      "video/final/thumbnail.png", "video/manifest.json", "manifest.json"])
      assert.ok(files.has(`${root}/${name}`), name);
    // The very bytes of the approved render: nothing is encoded again.
    assert.deepEqual(files.get(`${root}/video/final/video.mp4`), await readFile(item.video!.file));
    assert.deepEqual(files.get(`${root}/video/final/thumbnail.png`), await readFile(item.video!.thumbnailFile));
    // Only the time the ZIP took: no scene was rendered.
    assert.deepEqual(Object.keys(timings), ["zip"]);
  });
});

test("export of several products puts each product's own final video in its own folder", async () => {
  await withDirectory(async directory => {
    const products = await Promise.all([0, 1, 2, 3].map(index => product(directory, index)));
    const files = await package_(directory, products);
    for (const [index, item] of products.entries()) {
      const root = `Tee-${index}__${ids[index]}`;
      assert.equal(files.get(`${root}/video/final/video.mp4`)?.toString(), `final video of product ${index}`);
      const video = JSON.parse(files.get(`${root}/video/manifest.json`)!.toString());
      assert.equal(video.videoId, item.video!.id);
      assert.equal(video.version, item.video!.version);
      assert.equal(video.storageVersion, item.video!.storageVersion, "the storage version the seller approved");
      assert.equal(video.thumbnailStorageVersion, item.video!.thumbnailVersion);
    }
    assert.ok(![...files.keys()].some(name => name.includes("video/scenes")), "no clip of each scene");
  });
});

test("the manifests say the package has the final video and no clip of each scene", async () => {
  await withDirectory(async directory => {
    const item = await product(directory, 0);
    const files = await package_(directory, [item]);
    const root = `Tee-0__${ids[0]}`;
    const manifest = JSON.parse(files.get(`${root}/manifest.json`)!.toString());
    assert.equal(manifest.includesSceneClips, false);
    assert.deepEqual(manifest.video, { videoId: item.video!.id, version: 2, storageVersion: item.video!.storageVersion });
    assert.deepEqual(manifest.missing, []);
    assert.ok(manifest.files.some((file: { path: string }) => file.path === "video/manifest.json"));
    assert.ok(!manifest.files.some((file: { path: string }) => file.path.startsWith("video/scenes/")));
    const video = JSON.parse(files.get(`${root}/video/manifest.json`)!.toString());
    assert.equal(video.includesSceneClips, false);
    assert.deepEqual(video.files.map((file: { path: string }) => file.path), ["final/video.mp4", "final/thumbnail.png"]);
    assert.equal(JSON.parse(files.get("manifest.json")!.toString()).includesSceneClips, false);
  });
});

test("a product whose video was rejected is packaged without a video", async () => {
  await withDirectory(async directory => {
    const files = await package_(directory, [await product(directory, 0, false)]);
    const root = `Tee-0__${ids[0]}`;
    assert.ok(files.has(`${root}/design/design-01.png`));
    assert.ok(files.has(`${root}/video/`), "the empty video folder stays");
    assert.ok(![...files.keys()].some(name => name.startsWith(`${root}/video/`) && name !== `${root}/video/`));
    const manifest = JSON.parse(files.get(`${root}/manifest.json`)!.toString());
    assert.equal(manifest.video, null);
    assert.deepEqual(manifest.missing, ["video"]);
  });
});

test("a missing final video fails the export clearly instead of making it again", async () => {
  await withDirectory(async directory => {
    const item = await product(directory, 0);
    await rm(item.video!.file);
    await assert.rejects(package_(directory, [item]), (error: unknown) =>
      error instanceof FinalVideoUnavailableError && failureCode(error, false) === "FinalVideoUnavailable");
    const empty = await product(directory, 1);
    await writeFile(empty.video!.file, "");
    await assert.rejects(package_(directory, [empty]), FinalVideoUnavailableError);
  });
});

test("a final video without the storage version it was approved at is refused", async () => {
  await withDirectory(async directory => {
    const item = await product(directory, 0);
    await assert.rejects(package_(directory, [{ ...item, video: { ...item.video!, storageVersion: "" } }]), FinalVideoUnavailableError);
    await assert.rejects(package_(directory, [{ ...item, video: { ...item.video!, thumbnailVersion: "" } }]), FinalVideoUnavailableError);
    await assert.rejects(package_(directory, [{ ...item, video: { ...item.video!, version: 0 } }]), /Invalid approved video version/);
  });
});

test("the export payload's final video is taken at the version the API pinned, and never without it", () => {
  const manifest = { schemaVersion: 1 as const, productId: ids[0]!, videoId: videoIds[0]!, version: 3, mode: "standard" as const,
    fingerprint: "f".repeat(64), approvedRevision: 2, video: "video.mp4" as const, thumbnail: "thumbnail.png" as const, scenes: [] };
  const payload: ExportPayload = { exportId: ids[1]!, videoId: videoIds[0]!, videoStorageKey: "videos/final", videoStorageVersion: "1701",
    thumbnailStorageKey: "videos/thumbnail", thumbnailStorageVersion: "1702", manifest, productName: "Tee" };
  const files = new Map([["video.mp4", { file: "/tmp/video.mp4" }], ["thumbnail.png", { file: "/tmp/thumbnail.png" }]]);

  assert.deepEqual(approvedFinalVideo(payload, files), { id: videoIds[0], version: 3, storageVersion: "1701", file: "/tmp/video.mp4",
    thumbnailFile: "/tmp/thumbnail.png", thumbnailVersion: "1702" });
  // Not rendered for this export (an old scenes-only job), or rendered but not downloaded: the export fails.
  assert.throws(() => approvedFinalVideo({ ...payload, videoStorageKey: null, videoStorageVersion: null }, files), FinalVideoUnavailableError);
  assert.throws(() => approvedFinalVideo({ ...payload, thumbnailStorageVersion: null }, files), FinalVideoUnavailableError);
  assert.throws(() => approvedFinalVideo(payload, new Map([["thumbnail.png", { file: "/tmp/thumbnail.png" }]])), FinalVideoUnavailableError);
  // A product whose video was rejected has none to take.
  const rejected = { schemaVersion: 1 as const, productId: ids[0]!, videoId: null, scenes: [] };
  assert.equal(approvedFinalVideo({ ...payload, videoId: null, manifest: rejected }, new Map()), null);
});

test("the ZIP refuses a scene clip and a video file without its approved video", async () => {
  await withDirectory(async directory => {
    const file = join(directory, "clip.mp4");
    await writeFile(file, "clip");
    const scene = { id: ids[0]!, name: "Tee", type: "tshirt", assets: [{ id: "v", path: "video/scenes/v001/scene-01.mp4", file }] };
    await assert.rejects(createBatchZipParts(directory, [scene], 1024 * 1024, AbortSignal.timeout(5000)), /Unsafe/);
    const loose = { id: ids[0]!, name: "Tee", type: "tshirt", assets: [{ id: "v", path: "video/final/video.mp4", file }] };
    await assert.rejects(createBatchZipParts(directory, [loose], 1024 * 1024, AbortSignal.timeout(5000)), /without its approved video/);
  });
});
