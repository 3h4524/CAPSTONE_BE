import { sceneWindows } from "@apcs/video-composition";
import type { RenderProps, Storyboard } from "./contracts";
import { aiClipFilter } from "./direct-scene";

const fps = 30;
const seconds = (frames: number) => String(Math.round(frames / fps * 1e6) / 1e6);

/** Frames of the final video that FFmpeg takes straight from an AI scene's clip. `untaggedColor`: see aiClipFilter. */
export type ClipSegment = { kind: "clip"; start: number; frames: number; sceneOrder: number; clip: string; untaggedColor?: boolean };
/** Frames of the final video that the browser draws: every scene that is not a plain AI clip, run together. */
export type DrawnSegment = { kind: "drawn"; start: number; frames: number };
export type Segment = ClipSegment | DrawnSegment;
/** The music as FFmpeg mixes it: the same part of the track, at the same time, volume and fades as the composition plays it. */
export type MusicMix = { file: string; offsetSeconds: string; filter: string };
export type SegmentPlan = { totalFrames: number; segments: Segment[]; music: MusicMix | null };

/**
 * How the final video can be made by segments: an AI scene that has its clip, no caption, no text of the seller's shown during it
 * and no transition reaching into its frames looks in the video exactly as its clip does (cropped and scaled), so FFmpeg reads
 * it from the clip; every other frame (photo motion, captions, text, transitions) the browser draws, on the same composition
 * the whole video is drawn with, for just those frames. Null when the video must be drawn whole: a video planned before the
 * output timeline, a timeline whose scenes do not fill the video, or a video with no plain AI scene (nothing to gain). Music is
 * worked out apart, by musicMix, since it needs the track's length.
 */
export function segmentPlan(props: Pick<RenderProps, "storyboard" | "clips">): Omit<SegmentPlan, "music"> | null {
  const { storyboard, clips = {} } = props;
  const totalFrames = storyboard.outputDurationFrames;
  if (totalFrames == null || storyboard.scenes.reduce((sum, scene) => sum + scene.durationFrames, 0) !== totalFrames) return null;
  const overlays = storyboard.videoEdit?.overlays ?? [];
  const windows = sceneWindows(storyboard.scenes);
  const segments: Segment[] = [];
  storyboard.scenes.forEach((scene, index) => {
    const window = windows[index]!;
    const start = window.start, end = start + scene.durationFrames;
    const clip = clips[scene.sceneOrder];
    const plain = scene.generationStrategy === "ai_shot" && clip && !scene.text
      && window.transitionIn.frames === 0 && window.transitionOut.frames === 0
      && !overlays.some(item => item.startFrame < end && item.endFrame > start);
    if (plain) { segments.push({ kind: "clip", start, frames: scene.durationFrames, sceneOrder: scene.sceneOrder, clip }); return; }
    const last = segments.at(-1);
    if (last?.kind === "drawn") last.frames += scene.durationFrames;
    else segments.push({ kind: "drawn", start, frames: scene.durationFrames });
  });
  return segments.some(item => item.kind === "clip") ? { totalFrames, segments } : null;
}

/**
 * The FFmpeg filter that plays the music as the composition's Music does: from `sourceOffsetFrames` into the track (the input is
 * seeked there), at `volume`, fading in from its start and out to silence at the video's last frame, starting at `startFrame`,
 * silent before and after the track. Null when FFmpeg would not match it: the fades overlap (the composition takes the lower of
 * the two, FFmpeg would multiply them), the music starts after the video ends, or the track must loop (`trackSeconds` unknown or
 * too short for the time it plays).
 */
export function musicMix(storyboard: Storyboard, file: string, trackSeconds: number | null): MusicMix | null {
  const music = storyboard.videoEdit?.music;
  const total = storyboard.outputDurationFrames;
  if (!music || music.muted || total == null) return null;
  const playing = total - music.startFrame;
  if (playing <= 0 || music.fadeInFrames + music.fadeOutFrames > playing) return null;
  if (music.loop && (trackSeconds == null || trackSeconds - music.sourceOffsetFrames / fps < playing / fps)) return null;
  const filter = [
    "asetpts=PTS-STARTPTS",
    "aresample=48000",
    "aformat=sample_fmts=fltp:channel_layouts=stereo",
    `volume=${music.volume}`,
    ...(music.fadeInFrames > 0 ? [`afade=t=in:st=0:d=${seconds(music.fadeInFrames)}`] : []),
    ...(music.fadeOutFrames > 0 ? [`afade=t=out:st=${seconds(playing - music.fadeOutFrames)}:d=${seconds(music.fadeOutFrames)}`] : []),
    // Cut where the video ends before it is moved to its start, then padded with silence to the video's length.
    `atrim=end=${seconds(playing)}`,
    ...(music.startFrame > 0 ? [`adelay=delays=${Math.round(music.startFrame / fps * 1000)}:all=1`] : []),
    "apad",
    `atrim=end=${seconds(total)}`,
  ].join(",");
  return { file, offsetSeconds: seconds(music.sourceOffsetFrames), filter };
}

/**
 * One FFmpeg command that joins the segments in order, mixes the music and encodes the final video once, as the whole render
 * writes it: h264/yuv420p at 30 fps, BT.709 limited range, AAC when there is music, ready for streaming. `drawn` names the file
 * the browser drew for each drawn segment, by its index in the plan.
 */
export function joinArguments(storyboard: Storyboard, plan: SegmentPlan, drawn: Record<number, string>, output: string, preset = "medium"): string[] {
  const inputs: string[] = [];
  const filters: string[] = [];
  plan.segments.forEach((segment, index) => {
    if (segment.kind === "clip") {
      const scene = storyboard.scenes.find(item => item.sceneOrder === segment.sceneOrder)!;
      inputs.push("-i", segment.clip);
      filters.push(`[${index}:v]${[...aiClipFilter(storyboard, scene, segment.untaggedColor), `trim=end_frame=${segment.frames}`, "setpts=PTS-STARTPTS"].join(",")}[v${index}]`);
    } else {
      const file = drawn[index];
      if (!file) throw new Error(`Segment ${index + 1} was not drawn`);
      inputs.push("-i", file);
      filters.push(`[${index}:v]setpts=PTS-STARTPTS,trim=end_frame=${segment.frames},setsar=1,format=yuv420p[v${index}]`);
    }
  });
  filters.push(`${plan.segments.map((_, index) => `[v${index}]`).join("")}concat=n=${plan.segments.length}:v=1:a=0[v]`);
  const audio: string[] = [];
  if (plan.music) {
    inputs.push("-ss", plan.music.offsetSeconds, "-i", plan.music.file);
    filters.push(`[${plan.segments.length}:a]${plan.music.filter}[a]`);
    audio.push("-map", "[a]", "-c:a", "aac", "-b:a", "320k", "-ar", "48000", "-ac", "2");
  }
  return ["-y", "-v", "error", ...inputs, "-filter_complex", filters.join(";"), "-map", "[v]", ...audio, "-sn", "-dn",
    "-frames:v", String(plan.totalFrames), "-r", String(fps), "-c:v", "libx264", "-preset", preset, "-crf", "20", "-pix_fmt", "yuv420p",
    "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv",
    "-movflags", "+faststart", "-map_metadata", "-1", output];
}
