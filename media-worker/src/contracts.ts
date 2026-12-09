import { z } from "zod";

const region = z.object({ x: z.number().min(0).max(1), y: z.number().min(0).max(1), width: z.number().positive().max(1), height: z.number().positive().max(1) })
  .refine(value => value.x + value.width <= 1 && value.y + value.height <= 1, "Crop must stay inside the source image.");
const standardMotions = ["gentle", "contain_gentle", "static", "pan", "zoom", "zoom_out", "pan_left", "pan_up", "pan_down", "diagonal_up_right", "diagonal_up_left", "diagonal_down_right", "diagonal_down_left", "rotate_cw", "rotate_ccw", "rotate_zoom_cw", "rotate_zoom_ccw", "custom"] as const;
// The text animations of video-composition.tsx (OVERLAY_ANIMATIONS), kept here so the contract does not load React and Remotion.
const OVERLAY_ANIMATIONS = ["fade", "pop", "slide_up", "bounce", "typewriter", "word_pop", "highlight", "neon", "stamp", "pulse", "shine", "glitch"] as const;
// Older queued AI jobs persisted the template camera setting in ScenePlan.motion. AI clips do
// not use this field during composition, but accepting it lets those jobs render safely.
const aiCameraMotions = ["locked", "push_in", "pull_back", "orbit_left", "orbit_right", "pan_right", "gentle_tracking", "subtle_handheld"] as const;
const sceneFields = {
  mockupId: z.string().uuid(), sourceRevision: z.number().int().positive(), sourceHash: z.string().length(64), role: z.string(), sceneOrder: z.number().int().nonnegative(), durationFrames: z.number().int().min(30), crop: region, endCrop: region,
  startScale: z.number().min(.01).max(5).optional(), endScale: z.number().min(.01).max(5).optional(), startRotation: z.number().min(-9999).max(9999).optional(), endRotation: z.number().min(-9999).max(9999).optional(),
  trimStartFrames: z.number().int().min(0).max(870).default(0), trimEndFrames: z.number().int().min(0).max(870).default(0), transitionFrames: z.number().int().min(0).max(30).default(0),
  transition: z.enum(["none", "fade", "swipe", "zoom", "flash", "whip_pan", "blur", "cut"]), text: z.string().max(120), warnings: z.array(z.string()),
  aiCropPosition: z.object({ x: z.number().min(0).max(1), y: z.number().min(0).max(1) }).nullable().optional(),
};
export const sceneSchema = z.discriminatedUnion("generationStrategy", [
  z.object({ ...sceneFields, motion: z.enum(standardMotions), generationStrategy: z.literal("standard") }),
  z.object({ ...sceneFields, motion: z.enum([...standardMotions, ...aiCameraMotions]), generationStrategy: z.literal("ai_shot") }),
]);
const overlaySchema = z.object({ id: z.string().min(1), type: z.enum(["headline", "cta"]), text: z.string().min(1).max(120), startFrame: z.number().int().min(0).max(900), endFrame: z.number().int().min(15).max(900), x: z.number().min(-1).max(2), y: z.number().min(-1).max(2), align: z.enum(["left", "center", "right"]), preset: z.enum(["clean", "bold", "minimal", "solid", "pill", "outline"]), fontScale: z.number().min(.02).max(.2), textColor: z.string().regex(/^#[0-9A-Fa-f]{6}$/), backgroundColor: z.string().regex(/^#[0-9A-Fa-f]{6}$/), animation: z.enum(OVERLAY_ANIMATIONS).nullable().optional() }).refine(item => item.endFrame - item.startFrame >= 15 && (item.type !== "cta" || item.text.length <= 40));
const videoEditSchema = z.object({ version: z.literal(1), music: z.object({ trackId: z.string().uuid(), startFrame: z.number().int().min(0).max(900), sourceOffsetFrames: z.number().int().min(0).max(900), volume: z.number().min(0).max(1), fadeInFrames: z.number().int().min(0).max(150), fadeOutFrames: z.number().int().min(0).max(150), loop: z.boolean(), muted: z.boolean() }).nullable(), overlays: z.array(overlaySchema).max(12) }).nullable().optional();
export const aiShotSchema = z.object({ sceneOrder: z.number().int().nonnegative(), mockupId: z.string().uuid(), sourceHash: z.string().length(64), model: z.enum(["MiniMax-H3", "MiniMax-H3-Lite", "veo-3.1-fast-generate-preview", "veo-3.1-lite-generate-preview"]), preset: z.enum(["product_cinematic", "material_detail", "lifestyle_motion", "product_in_use", "cinematic_product_showcase", "cinematic_showcase_reference", "macro_detail_reveal", "macro_detail_reference", "fabric_glide_detail", "fabric_glide_reference", "lifestyle_in_use", "product_on_model_reference", "lights_on_reveal", "fabric_orbit_reference", "creator_pov_ugc", "everyday_story_moment", "signature_product_reveal"]), prompt: z.string().min(1).max(7000), durationSeconds: z.number().int().min(4).max(15), fingerprint: z.string().length(64), providerKey: z.enum(["minimax", "gemini"]).optional(), modelKey: z.string().min(1).optional(), promptVersion: z.number().int().positive().optional(), sourceCrop: region.nullable().optional(), resolution: z.enum(["768P", "720P"]).optional(), pricePerSecondUsd: z.number().nonnegative().optional() }).refine(shot => shot.model === "MiniMax-H3" || shot.model === "MiniMax-H3-Lite" || [4, 6, 8].includes(shot.durationSeconds), "Unsupported duration for this AI video model");
const outputFormats = {
  square: { width: 1080, height: 1080, aspectRatio: "1:1" },
  portrait: { width: 1080, height: 1920, aspectRatio: "9:16" },
  landscape: { width: 1920, height: 1080, aspectRatio: "16:9" },
  classic_landscape: { width: 1440, height: 1080, aspectRatio: "4:3" },
  classic_portrait: { width: 1080, height: 1440, aspectRatio: "3:4" },
} as const;
export const storyboardSchema = z.object({ template: z.enum(["product_showcase", "design_detail", "variant_showcase"]), templateVersion: z.union([z.literal(1), z.literal(2)]), durationSeconds: z.number().int().min(1).max(30), outputDurationFrames: z.number().int().min(1).max(900).nullable().optional(), productType: z.string(), fingerprint: z.string().length(64), outputFormat: z.enum(["square", "portrait", "landscape", "classic_landscape", "classic_portrait"]).default("portrait"), width: z.number().int().positive().default(1080), height: z.number().int().positive().default(1920), aspectRatio: z.string().default("9:16"), mode: z.enum(["standard", "ai_shot"]).default("standard"), transitionOverlapFrames: z.number().int().min(0).max(30).default(0), aiShots: z.array(aiShotSchema).nullable().optional(), videoEdit: videoEditSchema, scenes: z.array(sceneSchema).min(1).max(4), durationPolicyVersion: z.number().int().min(1).max(2).default(1) })
  .refine(b => b.outputDurationFrames == null
    ? b.scenes.reduce((n, s) => n + s.durationFrames, 0) - b.transitionOverlapFrames === b.durationSeconds * 30
    : b.scenes.reduce((n, s) => n + s.durationFrames, 0) === b.outputDurationFrames, "Scene duration mismatch")
  .refine(b => b.mode === "standard" ? b.scenes.every(s => s.generationStrategy === "standard") && (b.aiShots?.length ?? 0) === 0 : (b.aiShots?.length ?? 0) === b.scenes.filter(s => s.generationStrategy === "ai_shot").length, "Scene generation strategy does not match storyboard mode")
  .superRefine((board, context) => {
    if (board.durationPolicyVersion < 2) return;
    if (board.durationSeconds < 5 || board.durationSeconds > 15)
      context.addIssue({ code: "custom", path: ["durationSeconds"], message: "New videos must be 5–15 seconds." });
    if (board.outputDurationFrames != null && (board.outputDurationFrames < 150 || board.outputDurationFrames > 450))
      context.addIssue({ code: "custom", path: ["outputDurationFrames"], message: "New videos must contain 150–450 frames." });
    board.scenes.forEach((scene, index) => {
      // `durationFrames` is the scene's length in the video, after it was trimmed (the planner writes the source length minus
      // both trims), and `trimStartFrames` is only where an AI clip starts playing. So a cut that leaves 2 seconds of a
      // 6-second clip has trims longer than the scene itself, and is a valid cut; only a scene with nothing left is not.
      if (scene.durationFrames < 1 || scene.durationFrames > 450)
        context.addIssue({ code: "custom", path: ["scenes", index], message: "A new video scene has an invalid duration or trim." });
    });
  })
  .refine(b => { const expected = outputFormats[b.outputFormat]; return b.width === expected.width && b.height === expected.height && b.aspectRatio === expected.aspectRatio; }, "Output format dimensions do not match");
export const uploadSchema = z.object({ url: z.string().url(), fields: z.record(z.string(), z.string()), storageKey: z.string(), resourceType: z.enum(["image", "video", "raw"]) });
export const workerJobSchema = z.object({ id: z.string().uuid(), leaseToken: z.string().uuid(), kind: z.enum(["render", "export_zip"]), payload: z.unknown(), assets: z.array(z.object({ mockupId: z.string().uuid(), url: z.string().url(), fileName: z.string() })).max(100), uploads: z.record(z.string(), uploadSchema) });
export const renderPayloadSchema = z.object({ videoId: z.string().uuid(), storyboard: storyboardSchema, aiShotStates: z.array(z.object({ sceneOrder: z.number().int(), fingerprint: z.string(), status: z.string() })).optional() });
const modelPhotosSchema = z.array(z.object({ mockupId: z.string().uuid(), sourceHash: z.string().length(64), source: z.string().regex(/^model-photos\/[a-f0-9-]{36}\.png$/) }).strict()).max(8).optional();
const videoManifestSchema = z.object({ schemaVersion: z.literal(1), productId: z.string().uuid(), videoId: z.string().uuid(), version: z.number().int(), mode: z.enum(["standard", "ai_shot"]), fingerprint: z.string(), approvedRevision: z.number(), video: z.literal("video.mp4").nullish(), thumbnail: z.literal("thumbnail.png").nullish(), scenes: z.array(z.object({ order: z.number(), mockupId: z.string().uuid(), sourceRevision: z.number(), sourceHash: z.string().length(64), generationStrategy: z.enum(["standard", "ai_shot"]), source: z.string() })), modelPhotos: modelPhotosSchema }).strict();
/** A product whose video the seller rejected at review: packaged with its other files, without a video. */
const productManifestSchema = z.object({ schemaVersion: z.literal(1), productId: z.string().uuid(), videoId: z.null(), scenes: z.array(z.never()).max(0), modelPhotos: modelPhotosSchema }).strict();
export const exportPayloadSchema = z.object({ exportId: z.string().uuid(), videoId: z.string().uuid().nullish(), videoStorageKey: z.string().nullish(), videoStorageVersion: z.string().nullish(), thumbnailStorageKey: z.string().nullish(), thumbnailStorageVersion: z.string().nullish(), manifest: z.union([videoManifestSchema, productManifestSchema]),
  productName: z.string().nullable().optional(), productType: z.string().nullable().optional(),
  approvedMockups: z.array(z.object({ id: z.string().uuid(), storageKey: z.string(), storageVersion: z.string().nullable(), sha256: z.string().nullable(), revision: z.number().int(), aiMade: z.boolean().optional() })).optional(),
  designs: z.array(z.object({ id: z.string().uuid(), storageKey: z.string(), storageVersion: z.string().nullable(), sha256: z.string().nullable(), revision: z.number().int(), fileFormat: z.string().nullable().optional() })).optional(),
  listing: z.object({ title: z.string(), description: z.string(), tags: z.array(z.string()), version: z.number().int() }).nullable().optional(),
  storyboard: storyboardSchema.nullable().optional(),
  sources: z.object({ version: z.number().int(), videoId: z.string().uuid(), storyboardFingerprint: z.string(), scenes: z.array(z.object({ sceneOrder: z.number().int(), mockupId: z.string().uuid(), sourceRevision: z.number().int(), sourceHash: z.string().length(64), imageStorageKey: z.string(), imageStorageVersion: z.string().nullable(), clipFingerprint: z.string().nullable(), clipStorageKey: z.string().nullable(), clipStorageVersion: z.string().nullable() })) }).nullable().optional(),
  etsyGuide: z.string().max(65536).nullable().optional()
}).refine(payload => (payload.videoId ?? null) === payload.manifest.videoId, "The package's video does not match its manifest");
export type Storyboard = z.infer<typeof storyboardSchema>;
export type Scene = z.infer<typeof sceneSchema>;
export type WorkerJob = z.infer<typeof workerJobSchema>;
export type ExportPayload = z.infer<typeof exportPayloadSchema>;
export type Upload = z.infer<typeof uploadSchema>;
export type RenderProps = { storyboard: Storyboard; sources: Record<string, { url: string; width: number; height: number }>; clips?: Record<number, string>; music?: string };
/**
 * One scene of a video on its own, for Export ZIP. It has no sound: the music belongs to the whole video. `finalVideo` is the
 * final video's file when the package carries it, which a scene with no transition into it is cut from.
 */
export type SceneRenderProps = Omit<RenderProps, "music"> & { sceneOrder: number; finalVideo?: string };
export interface MediaQa { codec: string; pixelFormat: string; width: number; height: number; fps: number; durationSeconds: number; bytes: number; hasAudio: boolean; fullDecode: boolean }
