export type VideoRegion = { x: number; y: number; width: number; height: number };
export type StandardVideoScene = {
  mockupId: string;
  sceneOrder: number;
  durationFrames: number;
  crop: VideoRegion;
  endCrop: VideoRegion;
  startScale?: number;
  endScale?: number;
  startRotation?: number;
  endRotation?: number;
  motion: string;
  transition: VideoTransition;
  text: string;
};
export type StandardVideoOutput = { width: number; height: number };
export type StandardVideoStoryboard = { durationSeconds: number; width: number; height: number; scenes: StandardVideoScene[] };
export type StandardVideoSource = { url: string; width: number; height: number };
export type VideoTransition = "none" | "fade" | "swipe" | "zoom" | "flash" | "whip_pan" | "blur" | "cut";
export type TransitionSide = "incoming" | "outgoing";
export type ShotImageGeometry =
  | { mode: "contain"; scale: number }
  | { mode: "crop"; width: number; height: number; left: number; top: number };

const clamp = (value: number) => Math.min(1, Math.max(0, value));
const mix = (start: number, end: number, progress: number) => start + (end - start) * progress;
const stable = (value: number) => Math.round(value * 1_000_000) / 1_000_000;

export const getSceneFrame = (scene: StandardVideoScene, frame: number) => {
  const progress = clamp(frame / Math.max(1, scene.durationFrames - 1));
  const crop = Object.fromEntries(([
    "x", "y", "width", "height",
  ] as const).map(key => [key, stable(mix(scene.crop[key], scene.endCrop[key], progress))])) as VideoRegion;
  return {
    crop,
    opacity: 1,
    containScale: scene.motion === "contain_gentle" ? stable(.97 + .03 * progress) : 1,
    scale: stable(mix(scene.startScale ?? 1, scene.endScale ?? 1, progress)),
    rotation: stable(mix(scene.startRotation ?? 0, scene.endRotation ?? 0, progress)),
  };
};

export const getTransitionFrameStyle = (transition: VideoTransition, frame: number, overlapFrames: number, side: TransitionSide) => {
  if (overlapFrames <= 0 || transition === "none" || transition === "cut") return { opacity: 1, transform: "none", clipPath: "none", filter: "none", flashOpacity: 0 };
  const progress = clamp(frame / Math.max(1, overlapFrames - 1));
  if (transition === "fade") return { opacity: side === "incoming" ? progress : 1, transform: "none", clipPath: "none", filter: "none", flashOpacity: 0 };
  if (transition === "swipe") return { opacity: 1, transform: "none", clipPath: side === "incoming" ? `inset(0 ${(1 - progress) * 100}% 0 0)` : "none", filter: "none", flashOpacity: 0 };
  if (transition === "zoom") return { opacity: side === "incoming" ? .35 + .65 * progress : 1, transform: `scale(${side === "incoming" ? .9 + .1 * progress : 1 + .08 * progress})`, clipPath: "none", filter: "none", flashOpacity: 0 };
  // Flash peaks on the scene boundary, then drops away quickly. A sine curve peaks halfway
  // through the incoming clip, which makes the flash look delayed after the new scene is visible.
  if (transition === "flash") return { opacity: 1, transform: "none", clipPath: "none", filter: "none", flashOpacity: Math.pow(1 - progress, 2.4) * .88 };
  if (transition === "whip_pan") return { opacity: 1, transform: `translateX(${side === "incoming" ? (1 - progress) * 100 : -progress * 12}%)`, clipPath: "none", filter: `blur(${(side === "incoming" ? 1 - progress : progress) * 7}px)`, flashOpacity: 0 };
  return { opacity: side === "incoming" ? progress : 1, transform: "none", clipPath: "none", filter: side === "incoming" ? `blur(${(1 - progress) * 14}px)` : "none", flashOpacity: 0 };
};

/** The frames the transition into a scene lasts: none into the first scene, for no transition, or for a cut. */
export const transitionWindowFrames = (transition: VideoTransition | undefined, frames: number | undefined, sceneIndex: number) =>
  sceneIndex > 0 && transition && transition !== "none" && transition !== "cut" ? Math.max(0, Math.round(frames ?? 0)) : 0;

/** A stretch of the video, in its frames: from `start`, for `frames`. */
export type FrameWindow = { start: number; frames: number };
/**
 * Where a scene is in a video with an output timeline. Its own frames play from `start` for `durationFrames`. The transition into
 * it is centred on that boundary, as the timeline editor shows and plays it: `floor(frames / 2)` before, the rest after. The
 * scene is drawn from `from` (the start of the transition into it, frozen on its first frame until `start`) to `until` (the end
 * of the transition out of it, frozen on its last frame after its own end).
 */
export type SceneWindow = { start: number; durationFrames: number; from: number; until: number; transitionIn: FrameWindow; transitionOut: FrameWindow };

export const sceneWindows = (scenes: ReadonlyArray<{ durationFrames: number; transition?: VideoTransition; transitionFrames?: number }>): SceneWindow[] => {
  let start = 0;
  const placed = scenes.map((scene, index) => {
    const frames = transitionWindowFrames(scene.transition, scene.transitionFrames, index);
    const window = { start, durationFrames: scene.durationFrames, transitionIn: { start: start - Math.floor(frames / 2), frames } };
    start += scene.durationFrames;
    return window;
  });
  return placed.map((scene, index) => {
    const end = scene.start + scene.durationFrames;
    const transitionOut = placed[index + 1]?.transitionIn ?? { start: end, frames: 0 };
    const from = scene.transitionIn.frames > 0 ? Math.max(0, Math.min(scene.start, scene.transitionIn.start)) : scene.start;
    return { ...scene, transitionOut, from, until: Math.max(end, transitionOut.start + transitionOut.frames) };
  });
};

/** True when `frame` is inside `window`. */
export const inWindow = (window: FrameWindow, frame: number) => window.frames > 0 && frame >= window.start && frame < window.start + window.frames;

export const getShotImageGeometry =(scene: StandardVideoScene, _source: StandardVideoSource, frame: number,
  output: StandardVideoOutput = { width: 1080, height: 2160 }): ShotImageGeometry => {
  const { crop, containScale } = getSceneFrame(scene, frame);
  if (scene.motion === "contain_gentle") return { mode: "contain", scale: containScale };
  // A crop is a normalized viewport, not an image-size hint. Map that viewport directly onto the
  // output canvas so this renderer has the exact same framing as the keyframe/timeline editor.
  // Deriving one uniform scale from the source dimensions made portrait keyframes drift or show
  // the wrong part of the image whenever their pixel aspect did not exactly equal the output.
  const width = output.width / crop.width;
  const height = output.height / crop.height;
  return {
    mode: "crop", width, height,
    left: -crop.x * width,
    top: -crop.y * height,
  };
};
