import type { CSSProperties, ReactNode } from "react";
import { AbsoluteFill, Audio, Easing, Freeze, Img, interpolate, OffthreadVideo, Sequence, spring, useCurrentFrame, useVideoConfig } from "remotion";

import { getSceneFrame, getShotImageGeometry, getTransitionFrameStyle, inWindow, sceneWindows, type SceneWindow, type StandardVideoScene, type StandardVideoSource, type VideoTransition } from "@apcs/video-composition";

/**
 * The composition of a promo video: photo scenes with their motion, AI clips, transitions, overlays and music.
 *
 * It is the one composition that both draws the final video (the media worker renders it with Remotion) and plays a video in the
 * browser before any file exists (the seller's preview), so what the seller approves is what is rendered.
 *
 * This file is the source. The frontend keeps a copy at `packages/video-composition/src/composition.tsx`, written by
 * `scripts/Sync-VideoComposition.ps1` (which also copies the helpers of `shared/video-composition`); CI fails when the copies differ.
 * It lives here, not in `shared/video-composition`, because it needs the `react` and `remotion` of the app that renders it.
 */

export type CompositionScene = StandardVideoScene & {
  transitionFrames?: number;
  trimStartFrames: number;
  generationStrategy: string;
  aiCropPosition?: { x: number; y: number } | null;
};
/**
 * How a text overlay comes in, lives and goes. `fade` (or none, for overlays saved before animations existed) is the plain fade
 * every overlay had; the others are the text effects of the editor's text templates. The backend and the media worker's
 * contract accept the same list.
 */
export const OVERLAY_ANIMATIONS = ["fade", "pop", "slide_up", "bounce", "typewriter", "word_pop", "highlight", "neon", "stamp", "pulse", "shine", "glitch"] as const;
export type OverlayAnimation = (typeof OVERLAY_ANIMATIONS)[number];
export type CompositionOverlay = {
  id: string; type: string; text: string; startFrame: number; endFrame: number; x: number; y: number;
  align: "left" | "center" | "right"; preset: string; fontScale: number; textColor: string; backgroundColor: string;
  animation?: OverlayAnimation | null;
};
export type CompositionMusic = {
  startFrame: number; sourceOffsetFrames: number; volume: number; fadeInFrames: number; fadeOutFrames: number; loop: boolean; muted: boolean;
};
export type CompositionStoryboard = {
  width: number; height: number; durationSeconds: number;
  outputDurationFrames?: number | null;
  transitionOverlapFrames: number;
  scenes: CompositionScene[];
  videoEdit?: { music?: CompositionMusic | null; overlays?: CompositionOverlay[] | null } | null;
};
/** `clips` and `music` are links the renderer can read: a local address in the media worker, a signed link in the browser. */
export type CompositionProps = {
  storyboard: CompositionStoryboard;
  sources: Record<string, StandardVideoSource>;
  clips?: Record<number, string>;
  music?: string;
};
export type SceneCompositionProps = Omit<CompositionProps, "music"> & { sceneOrder: number };

/** The frame each scene starts at in the final video, including legacy videos that overlap their scenes. */
export function sceneTimelineOffset(storyboard: CompositionStoryboard, sceneOrder: number): number {
  let offset = 0;
  const legacy = storyboard.outputDurationFrames == null;
  for (const scene of storyboard.scenes) {
    const overlap = scene.transitionFrames || (legacy ? storyboard.transitionOverlapFrames : 0);
    const start = legacy ? Math.max(0, offset - overlap) : offset;
    if (scene.sceneOrder === sceneOrder) return start;
    offset = legacy ? start + scene.durationFrames : offset + scene.durationFrames;
  }
  throw new Error("Scene is not in the video snapshot");
}

export const totalFrames = (storyboard: CompositionStoryboard) => storyboard.outputDurationFrames ?? storyboard.durationSeconds * 30;

function Caption({ text, width, height }: { text: string; width: number; height: number }) {
  const inset = Math.round(Math.min(width, height) * .074);
  const captionFontSize = Math.round(Math.min(width, height) * .048);
  return <div style={{ position: "absolute", bottom: Math.round(height * .079), left: inset, right: inset, padding: `${Math.round(captionFontSize * .54)}px ${Math.round(captionFontSize * .69)}px`, backgroundColor: "rgba(0,0,0,.72)", color: "white", fontSize: captionFontSize, lineHeight: 1.35, fontFamily: "Arial, sans-serif", textAlign: "center", overflowWrap: "anywhere" }}>{text}</div>;
}

function Shot({ scene, source, width, height }: { scene: CompositionScene; source: StandardVideoSource; width: number; height: number }) {
  const frame = useCurrentFrame();
  const { opacity, rotation, scale } = getSceneFrame(scene, frame);
  const geometry = getShotImageGeometry(scene, source, frame, { width, height });
  const style: CSSProperties = geometry.mode === "contain"
    ? { width: "100%", height: "100%", objectFit: "contain", transform: `scale(${geometry.scale * scale}) rotate(${rotation}deg)` }
    : { position: "absolute", width: geometry.width, height: geometry.height, maxWidth: "none", left: geometry.left, top: geometry.top, transform: `scale(${scale}) rotate(${rotation}deg)` };
  return <AbsoluteFill style={{ backgroundColor: "#111827", overflow: "hidden", opacity }}>
    <Img src={source.url} style={style} />
    {scene.text && <Caption text={scene.text} width={width} height={height} />}
  </AbsoluteFill>;
}

function AiClip({ src, width, height, text, trimStartFrames, cropPosition }: { src?: string; width: number; height: number; text: string; trimStartFrames: number; cropPosition?: { x: number; y: number } | null }) {
  if (!src) throw new Error("Missing AI Shot clip");
  return <AbsoluteFill style={{ backgroundColor: "#111827" }}><OffthreadVideo src={src} muted startFrom={trimStartFrames} style={{ width, height, objectFit: "cover", objectPosition: `${(cropPosition?.x ?? .5) * 100}% ${(cropPosition?.y ?? .5) * 100}%` }} />
    {text && <Caption text={text} width={width} height={height} />}
  </AbsoluteFill>;
}

function SceneMedia({ scene, storyboard, sources, clips }: { scene: CompositionScene; storyboard: CompositionStoryboard; sources: CompositionProps["sources"]; clips?: CompositionProps["clips"] }) {
  const source = sources[scene.mockupId];
  if (!source) throw new Error("Missing immutable scene source");
  return scene.generationStrategy === "ai_shot"
    ? <AiClip src={clips?.[scene.sceneOrder]} width={storyboard.width} height={storyboard.height} text={scene.text} trimStartFrames={scene.trimStartFrames} cropPosition={scene.aiCropPosition} />
    : <Shot scene={scene} source={source} width={storyboard.width} height={storyboard.height} />;
}

const clamp01 = (value: number) => Math.min(1, Math.max(0, value));
/** A number in [0, 1) that is the same for the same input on every render, for jitter that must not flicker between renders. */
const noise = (seed: number) => { const value = Math.sin(seed * 12.9898) * 43758.5453; return value - Math.floor(value); };
const rgba = (hex: string, alpha: number) => {
  const value = Number.parseInt(hex.slice(1), 16);
  return `rgba(${(value >> 16) & 255},${(value >> 8) & 255},${value & 255},${alpha})`;
};
/** Frames a text takes to leave at the end of its time, for every animation but the plain fade. */
const EXIT_FRAMES = 8;

/** The overlay's text with each character typed in turn; the rest is kept, invisible, so the box never changes size. */
function Typed({ text, frame, color }: { text: string; frame: number; color: string }) {
  const characters = Array.from(text);
  const perCharacter = characters.length > 40 ? 1 : 2;
  const shown = Math.min(characters.length, Math.floor(frame / perCharacter) + 1);
  const typing = shown < characters.length;
  const caretVisible = typing || Math.floor(frame / 15) % 2 === 0;
  return <>{characters.slice(0, shown).join("")}<span style={{ display: "inline-block", width: 0, overflow: "visible" }}><span style={{ display: "inline-block", width: "0.08em", height: "1em", marginLeft: "0.04em", verticalAlign: "-0.12em", backgroundColor: color, opacity: caretVisible ? 1 : 0 }} /></span><span style={{ opacity: 0 }}>{characters.slice(shown).join("")}</span></>;
}

/** The overlay's text with its words popping in one after another. */
function PoppedWords({ text, frame, fps }: { text: string; frame: number; fps: number }) {
  let word = -1;
  return <>{text.split(/(\s+)/).map((part, index) => {
    if (!part.trim()) return part;
    word += 1;
    const start = word * 4;
    const progress = frame < start ? 0 : spring({ frame: frame - start, fps, config: { damping: 12, stiffness: 210, mass: .6 } });
    return <span key={index} style={{ display: "inline-block", opacity: clamp01(progress * 1.6), transform: `translateY(${(1 - progress) * .6}em) scale(${.6 + .4 * progress})` }}>{part}</span>;
  })}</>;
}

/** What one animation does to the box and its text on one frame. */
type OverlayFrame = { transform: string; opacity: number; box?: CSSProperties; content?: ReactNode; behind?: ReactNode; front?: ReactNode };

function animateOverlay(item: CompositionOverlay, animation: OverlayAnimation, local: number, remaining: number, fps: number): OverlayFrame {
  const out = clamp01(1 - remaining / EXIT_FRAMES);
  const leave = 1 - out;
  switch (animation) {
    case "pop": {
      const scale = spring({ frame: local, fps, config: { damping: 11, stiffness: 180, mass: .7 } }) * (1 - .2 * out);
      return { transform: `scale(${scale})`, opacity: clamp01(local / 4) * leave };
    }
    case "slide_up": {
      const progress = spring({ frame: local, fps, config: { damping: 18, stiffness: 120 } });
      return { transform: `translateY(${(1 - progress) * .9 - out * .5}em)`, opacity: clamp01(progress * 1.4) * leave };
    }
    case "bounce": {
      const progress = spring({ frame: local, fps, config: { damping: 7, stiffness: 140, mass: .8 } });
      return { transform: `translateY(${(progress - 1) * 2.2}em) scale(${1 - .15 * out})`, opacity: clamp01(local / 3) * leave };
    }
    case "typewriter":
      return { transform: "none", opacity: clamp01(local / 3) * leave, content: <Typed text={item.text} frame={local} color={item.textColor} /> };
    case "word_pop":
      return { transform: `scale(${1 - .1 * out})`, opacity: leave, content: <PoppedWords text={item.text} frame={local} fps={fps} /> };
    case "highlight": {
      const sweep = interpolate(local, [4, 20], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp", easing: Easing.out(Easing.cubic) });
      return {
        transform: "rotate(-2deg)", opacity: clamp01(local / 5) * leave, box: { background: "transparent" },
        behind: <span style={{ position: "absolute", left: "-0.1em", right: "-0.1em", top: "12%", bottom: "8%", backgroundColor: item.backgroundColor, borderRadius: "0.12em", transform: `scaleX(${sweep}) skewX(-8deg)`, transformOrigin: "left center" }} />,
      };
    }
    case "neon": {
      const flicker = local < 16 ? (noise(Math.floor(local / 2) + 1) > .35 ? 1 : .25) : .85 + .15 * Math.sin(local / 6);
      const glow = item.textColor;
      return {
        transform: "none", opacity: Math.max(.35, flicker) * clamp01(local / 2) * leave,
        box: { textShadow: `0 0 0.04em #FFFFFF, 0 0 ${.12 * flicker}em ${glow}, 0 0 ${.3 * flicker}em ${glow}, 0 0 ${.65 * flicker}em ${glow}`, boxShadow: item.preset === "outline" ? `0 0 ${.35 * flicker}em ${glow}, inset 0 0 ${.25 * flicker}em ${glow}` : undefined },
      };
    }
    case "stamp": {
      const impact = Easing.in(Easing.quad)(clamp01(local / 7));
      const shake = local >= 7 && local < 13 ? (noise(local) - .5) * .08 * (1 - (local - 7) / 6) : 0;
      return {
        transform: `translate(${shake}em, ${-shake}em) scale(${(2.4 - 1.4 * impact) * (1 + .1 * out)}) rotate(${-14 + 8 * impact}deg)`,
        opacity: clamp01(local / 2) * leave,
        box: { textTransform: "uppercase", letterSpacing: "0.04em", fontWeight: 900, boxShadow: `inset 0 0 0 0.06em ${item.backgroundColor}, inset 0 0 0 0.12em ${item.textColor}` },
      };
    }
    case "pulse": {
      const scale = spring({ frame: local, fps, config: { damping: 11, stiffness: 180, mass: .7 } });
      const beat = local > 15 ? Math.max(0, Math.sin((2 * Math.PI * (local - 15)) / 30)) ** 2 : 0;
      const ring = local > 15 ? ((local - 15) % 30) / 30 : 0;
      return {
        transform: `scale(${scale * (1 + .06 * beat) * (1 - .2 * out)})`, opacity: clamp01(local / 4) * leave,
        box: { boxShadow: local > 15 ? `0 0 0 ${ring * .5}em ${rgba(item.backgroundColor, .55 * (1 - ring))}` : undefined },
      };
    }
    case "shine": {
      const progress = spring({ frame: local, fps, config: { damping: 18, stiffness: 120 } });
      const sweep = clamp01(((local - 10) % 50) / 22);
      return {
        transform: `translateY(${(1 - progress) * .6}em)`, opacity: clamp01(progress * 1.4) * leave, box: { overflow: "hidden" },
        front: local >= 10 && sweep < 1 ? <span style={{ position: "absolute", inset: 0, background: "linear-gradient(105deg, transparent 35%, rgba(255,255,255,.7) 50%, transparent 65%)", transform: `translateX(${-120 + 240 * sweep}%)` }} /> : undefined,
      };
    }
    case "glitch": {
      const active = local < 12 || local % 45 < 4;
      const split = active ? (noise(local + 3) - .5) * .18 : .02;
      const jitter = active ? (noise(local + 7) - .5) * .1 : 0;
      return {
        transform: `translateX(${jitter}em)`, opacity: (local < 12 && noise(local) < .2 ? .4 : 1) * clamp01(local / 2) * leave,
        box: { textShadow: `${split}em 0 #FF004D, ${-split}em 0 #00E5FF` },
      };
    }
    default:
      return { transform: "none", opacity: clamp01(Math.min(local, remaining) / 6) };
  }
}

/**
 * One text overlay on one frame of the video: where it sits, how it looks and how its animation has it now. The rendered video,
 * the seller's preview and the full video editor all draw text with it, so a text looks the same wherever it is seen.
 * `interactive` lets the editor select it and, with `onDragStart`, move it; the text carries `data-overlay-id` so the editor can
 * find it under other controls.
 */
export function OverlayText({ item, frame, width, height, interactive }: {
  item: CompositionOverlay; frame: number; width: number; height: number;
  interactive?: { selected: boolean; label: string; onSelect: () => void; onDragStart?: (clientX: number, clientY: number) => void };
}) {
  const { fps } = useVideoConfig();
  const local = frame - item.startFrame;
  const remaining = item.endFrame - 1 - frame;
  const size = Math.round(item.fontScale * Math.min(width, height));
  // Overlays saved before animations keep exactly the look they had.
  const legacy = !item.animation;
  const transparent = item.preset === "minimal" || item.preset === "outline";
  const cta = item.type === "cta";
  const animated = animateOverlay(item, item.animation ?? "fade", local, remaining, fps);
  const style: CSSProperties = {
    // As wide as its text, up to 78% of the frame wherever it sits: left alone, an absolute box only gets the room between its
    // left edge and the frame's right edge, so the same text would wrap differently as it moves.
    position: "absolute", left: `${item.x * 100}%`, top: `${item.y * 100}%`, width: "max-content", maxWidth: "78%",
    padding: legacy ? (cta ? "18px 30px" : "10px 16px") : (cta ? "0.45em 0.95em" : "0.3em 0.55em"),
    color: item.textColor, background: transparent ? "transparent" : item.backgroundColor,
    border: item.preset === "outline" ? `${legacy ? 3 : Math.max(2, Math.round(size * .06))}px solid ${item.textColor}` : undefined,
    borderRadius: item.preset === "pill" ? 999 : legacy ? 8 : Math.round(size * .22),
    fontFamily: "Arial, sans-serif", fontWeight: item.preset === "bold" || cta ? (legacy ? 700 : 800) : (legacy ? 500 : 600),
    fontSize: `${size}px`, lineHeight: 1.1, textAlign: item.align, overflowWrap: "anywhere",
    // A text without a box of its own stays readable over any picture.
    textShadow: !legacy && transparent ? "0 0.05em 0.25em rgba(0,0,0,.55)" : undefined,
    ...animated.box,
    transform: `translate(-50%, -50%) ${animated.transform}`, opacity: animated.opacity,
    cursor: interactive ? (interactive.onDragStart ? "move" : "pointer") : undefined,
    touchAction: interactive?.onDragStart ? "none" : undefined, userSelect: interactive ? "none" : undefined,
    outline: interactive?.selected ? "2px solid #2563eb" : undefined, outlineOffset: interactive ? 4 : undefined,
  };
  const body = animated.behind || animated.front
    ? <>{animated.behind}<span style={{ position: "relative" }}>{animated.content ?? item.text}</span>{animated.front}</>
    : animated.content ?? item.text;
  if (!interactive) return <div style={style}>{body}</div>;
  return <div role="button" tabIndex={0} aria-label={interactive.label} aria-pressed={interactive.selected} style={style} data-overlay-id={item.id}
    onPointerDown={event => { if (event.button !== 0 || !interactive.onDragStart) return; event.preventDefault(); event.stopPropagation(); interactive.onSelect(); interactive.onDragStart(event.clientX, event.clientY); }}
    onClick={event => { event.stopPropagation(); interactive.onSelect(); }}
    onKeyDown={event => { if (event.key === "Enter" || event.key === " ") { event.preventDefault(); event.stopPropagation(); interactive.onSelect(); } }}>{body}</div>;
}

function OverlayLayer({ storyboard, frameOffset = 0 }: { storyboard: CompositionStoryboard; frameOffset?: number }) {
  const frame = useCurrentFrame() + frameOffset; const overlays = storyboard.videoEdit?.overlays ?? [];
  return <>{overlays.filter(item => frame >= item.startFrame && frame < item.endFrame).map(item =>
    <OverlayText key={item.id} item={item} frame={frame} width={storyboard.width} height={storyboard.height} />)}</>;
}

function Music({ storyboard, src }: { storyboard: CompositionStoryboard; src?: string }) {
  const music = storyboard.videoEdit?.music; if (!music || music.muted || !src) return null;
  return <Sequence from={music.startFrame}><Audio src={src} startFrom={music.sourceOffsetFrames} loop={music.loop} volume={frame => {
    const fadeIn = music.fadeInFrames ? Math.min(1, frame / music.fadeInFrames) : 1;
    const remaining = totalFrames(storyboard) - music.startFrame - frame;
    const fadeOut = music.fadeOutFrames ? Math.min(1, Math.max(0, remaining / music.fadeOutFrames)) : 1;
    return music.volume * Math.min(fadeIn, fadeOut);
  }} /></Sequence>;
}

/** A video planned before the output timeline: a scene overlaps the end of the one before, and fades in over it. */
function LegacyTransitionLayer({ children, transitionIn, overlapFrames, sceneIndex, durationFrames, generationStrategy }: {
  children: ReactNode; transitionIn: VideoTransition; overlapFrames: number; sceneIndex: number; durationFrames: number; generationStrategy: string;
}) {
  const frame = useCurrentFrame();
  let opacity = 1;
  if (generationStrategy === "standard" && transitionIn === "fade") opacity = Math.min(frame / 8, Math.max(0, (durationFrames - 1 - frame) / 8));
  else if (generationStrategy === "ai_shot" && sceneIndex > 0 && overlapFrames > 0) opacity = interpolate(frame, [0, overlapFrames], [0, 1], { extrapolateRight: "clamp" });
  return <AbsoluteFill style={{ opacity }}>{children}</AbsoluteFill>;
}

/**
 * One scene drawn from `window.from` to `window.until` (its Sequence): the transition into it and out of it are centred on its
 * boundaries, as the timeline editor plays them. Before its own start it shows its first frame, after its end its last frame;
 * the scene after it is drawn on top.
 */
function TransitionLayer({ children, window, transitionIn, transitionOut }: {
  children: ReactNode; window: SceneWindow; transitionIn: VideoTransition; transitionOut: VideoTransition;
}) {
  const frame = useCurrentFrame() + window.from;
  let style = { opacity: 1, transform: "none", clipPath: "none", filter: "none", flashOpacity: 0 };
  if (inWindow(window.transitionIn, frame))
    style = getTransitionFrameStyle(transitionIn, frame - window.transitionIn.start, window.transitionIn.frames, "incoming");
  else if (inWindow(window.transitionOut, frame))
    style = { ...getTransitionFrameStyle(transitionOut, frame - window.transitionOut.start, window.transitionOut.frames, "outgoing"), flashOpacity: 0 };
  // The scene's own frames start `lead` frames into its Sequence; outside them it holds its first or last frame.
  const lead = window.start - window.from;
  const media = <Sequence from={lead} layout="none">{children}</Sequence>;
  const own = frame - window.start;
  return <AbsoluteFill style={{ opacity: style.opacity, transform: style.transform, clipPath: style.clipPath as CSSProperties["clipPath"], filter: style.filter }}>
    {own < 0 ? <Freeze frame={lead}>{media}</Freeze>
      : own >= window.durationFrames ? <Freeze frame={lead + Math.max(0, window.durationFrames - 1)}>{media}</Freeze>
        : media}
    {style.flashOpacity > 0 && <AbsoluteFill style={{ backgroundColor: "white", opacity: style.flashOpacity }} />}
  </AbsoluteFill>;
}

/** The whole video: every scene in order, with its transitions, the overlays and the music. */
export function Showcase({ storyboard, sources, clips = {}, music }: CompositionProps) {
  const windows = storyboard.outputDurationFrames == null ? null : sceneWindows(storyboard.scenes);
  let offset = 0;
  return <AbsoluteFill style={{ backgroundColor: "#111827" }}>{storyboard.scenes.map((scene, index) => {
    const key = `${scene.sceneOrder}-${scene.mockupId}`;
    const media = <SceneMedia scene={scene} storyboard={storyboard} sources={sources} clips={clips} />;
    const window = windows?.[index];
    if (window)
      return <Sequence key={key} from={window.from} durationInFrames={window.until - window.from}>
        <TransitionLayer window={window} transitionIn={scene.transition} transitionOut={storyboard.scenes[index + 1]?.transition ?? "none"}>{media}</TransitionLayer>
      </Sequence>;
    const overlapFrames = scene.transitionFrames || storyboard.transitionOverlapFrames;
    const from = Math.max(0, offset - overlapFrames);
    offset = from + scene.durationFrames;
    return <Sequence key={key} from={from} durationInFrames={scene.durationFrames}>
      <LegacyTransitionLayer transitionIn={scene.transition} overlapFrames={overlapFrames} sceneIndex={index} durationFrames={scene.durationFrames}
        generationStrategy={scene.generationStrategy}>{media}</LegacyTransitionLayer>
    </Sequence>;
  })}<OverlayLayer storyboard={storyboard} /><Music storyboard={storyboard} src={music} /></AbsoluteFill>;
}

/** One scene of the video on its own, as Export ZIP packages it: its picture and its text, without sound (the music belongs to the whole video). */
export function ExportScene({ storyboard, sources, clips = {}, sceneOrder }: SceneCompositionProps) {
  const scene = storyboard.scenes.find(item => item.sceneOrder === sceneOrder);
  if (!scene) throw new Error("Scene is not in the video snapshot");
  const offset = sceneTimelineOffset(storyboard, sceneOrder);
  return <AbsoluteFill style={{ backgroundColor: "#111827", overflow: "hidden" }}>
    <SceneMedia scene={scene} storyboard={storyboard} sources={sources} clips={clips} />
    <OverlayLayer storyboard={storyboard} frameOffset={offset} />
  </AbsoluteFill>;
}
