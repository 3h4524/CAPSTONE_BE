import { sceneWindows } from "@apcs/video-composition";
import { mkdir } from "node:fs/promises";
import { join } from "node:path";
import type { Storyboard } from "./contracts";
import { processOutput } from "./process";
import { inspectVideo } from "./qa";

/** A scene's clean frames in the approved final video, with an exclusive end. */
export type SceneCut = { sceneOrder: number; startFrame: number; durationFrames: number; trimmedStartFrames: number; trimmedEndFrames: number };
export type SceneClip = SceneCut & { file: string };

/** Uses the render's timeline, including the floor/ceil split of an odd transition frame count. */
export function sceneCutWindows(board: Storyboard): SceneCut[] {
  const total = board.outputDurationFrames ?? board.durationSeconds * 30;
  if (!Number.isSafeInteger(total) || total < 1 || !board.scenes.length ||
    new Set(board.scenes.map(scene => scene.sceneOrder)).size !== board.scenes.length ||
    board.scenes.some(scene => !Number.isSafeInteger(scene.sceneOrder) || scene.sceneOrder < 0 ||
      !Number.isSafeInteger(scene.durationFrames) || scene.durationFrames < 1)) throw new Error("Invalid scene timeline");

  let offset = 0;
  const legacy = board.scenes.map(scene => {
    const start = Math.max(0, offset - (scene.transitionFrames || board.transitionOverlapFrames));
    offset = start + scene.durationFrames;
    return start;
  });
  const windows = sceneWindows(board.scenes);
  return board.scenes.map((scene, index) => {
    const window = windows[index]!;
    let start: number, end: number, ownStart: number;
    if (board.outputDurationFrames != null) {
      ownStart = window.start;
      start = Math.max(ownStart, window.transitionIn.frames > 0 ? window.transitionIn.start + window.transitionIn.frames : ownStart);
      end = Math.min(ownStart + scene.durationFrames, window.transitionOut.frames > 0 ? window.transitionOut.start : total, total);
    } else {
      // Older renders overlapped scenes rather than centring transitions. Follow LegacyTransitionLayer exactly:
      // Standard fades have eight frames at either end; incoming AI fades last the whole overlap.
      ownStart = legacy[index]!;
      const fade = scene.generationStrategy === "standard" && scene.transition === "fade" ? 8 : 0;
      const incoming = scene.generationStrategy === "ai_shot" && index > 0 ? scene.transitionFrames || board.transitionOverlapFrames : 0;
      start = ownStart + Math.max(fade, incoming);
      end = Math.min(ownStart + scene.durationFrames - fade, legacy[index + 1] ?? total, total);
    }
    if (end <= start) throw new Error(`Scene ${scene.sceneOrder + 1} has no frames outside its transitions`);
    return { sceneOrder: scene.sceneOrder, startFrame: start, durationFrames: end - start,
      trimmedStartFrames: start - ownStart, trimmedEndFrames: ownStart + scene.durationFrames - end };
  });
}

/** Decode the final video once and encode only the clean frame ranges. Stream copy cannot cut between keyframes precisely. */
export function sceneCutArguments(input: string, cuts: SceneCut[], outputs: string[]): string[] {
  if (!cuts.length || cuts.length !== outputs.length) throw new Error("Missing scene cut output");
  const branches = cuts.map((_, index) => `[s${index}]`).join("");
  const filters = cuts.map((cut, index) => `[s${index}]trim=start_frame=${cut.startFrame}:end_frame=${cut.startFrame + cut.durationFrames},setpts=PTS-STARTPTS[v${index}]`);
  const args = ["-y", "-v", "error", "-i", input, "-filter_complex_threads", "1", "-filter_complex",
    [`[0:v:0]split=${cuts.length}${branches}`, ...filters].join(";")];
  for (const [index, cut] of cuts.entries()) args.push("-map", `[v${index}]`, "-an", "-sn", "-dn", "-frames:v", String(cut.durationFrames),
    "-r", "30", "-c:v", "libx264", "-preset", "veryfast", "-crf", "20", "-threads", "2", "-pix_fmt", "yuv420p",
    "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv",
    "-movflags", "+faststart", "-map_metadata", "-1", outputs[index]!);
  return args;
}

/** No browser, scene sources or rendering fallback: every exported scene comes from this approved final file. */
export async function cutFinalVideoScenes(input: string, board: Storyboard, directory: string, signal: AbortSignal): Promise<SceneClip[]> {
  signal.throwIfAborted();
  const cuts = sceneCutWindows(board);
  await mkdir(directory, { recursive: true });
  const outputs = cuts.map(cut => join(directory, `scene-${String(cut.sceneOrder + 1).padStart(2, "0")}.mp4`));
  await processOutput(process.env.FFMPEG_PATH ?? "ffmpeg", sceneCutArguments(input, cuts, outputs), signal);
  const clips: SceneClip[] = [];
  for (const [index, cut] of cuts.entries()) {
    const file = outputs[index]!;
    await inspectVideo(file, cut.durationFrames / 30, signal, board.width, board.height, false);
    clips.push({ ...cut, file });
  }
  return clips;
}
