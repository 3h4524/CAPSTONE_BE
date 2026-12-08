import { bundle } from "@remotion/bundler";
import { makeCancelSignal, openBrowser, renderMedia, selectComposition } from "@remotion/renderer";
import { fileURLToPath } from "node:url";
import { join } from "node:path";
import { createServer } from "node:http";
import { createReadStream } from "node:fs";
import { stat } from "node:fs/promises";
import { randomUUID } from "node:crypto";
import { availableParallelism } from "node:os";
import { processOutput } from "./process";
import { inspectVideo } from "./qa";
import { directSceneArguments, finalVideoSceneArguments } from "./direct-scene";
import { joinArguments, musicMix, segmentPlan, type SegmentPlan } from "./segmented-render";
import type { MediaQa, RenderProps, SceneRenderProps } from "./contracts";

// Remotion refuses a concurrency above the machine's core count, so a one-core host cannot render with 2.
// availableParallelism() counts the CPUs this process may use, which cpus() overstates under an affinity mask.
export const renderConcurrency = Math.max(1, Math.min(2, availableParallelism()));

const x264Presets = ["ultrafast", "superfast", "veryfast", "faster", "fast", "medium", "slow", "slower", "veryslow", "placebo"] as const;
type X264Preset = typeof x264Presets[number];
/** RENDER_X264_PRESET trades encode time for file size. Unset keeps Remotion's own default, so output does not change. */
function readX264Preset(value: string | undefined): X264Preset | undefined {
  const preset = value?.trim().toLowerCase();
  return x264Presets.find(item => item === preset);
}
const x264Preset = readX264Preset(process.env.RENDER_X264_PRESET);

// Without CHROME_EXECUTABLE Remotion uses its own Chrome Headless Shell, which draws frames much faster than a full Chrome
// or the distribution's Chromium. Set the variable only to force a particular browser.
const browserExecutable = () => process.env.CHROME_EXECUTABLE || null;
const ffmpeg = () => process.env.FFMPEG_PATH ?? "ffmpeg";
const ffprobe = () => process.env.FFPROBE_PATH ?? "ffprobe";
/** SEGMENTED_RENDER=off draws every video whole in the browser, as before the render by segments. */
const segmentedRender = () => process.env.SEGMENTED_RENDER?.trim().toLowerCase() !== "off";

/**
 * Remotion already wrote h264/yuv420p/30 fps (and AAC when there is music): only the container needs fixing for streaming.
 * That holds because renderMedia is given colorSpace "bt709". Left at its default, Remotion writes full-range yuvj420p, which
 * only the second encode used to turn into the limited-range yuv420p the technical QA requires.
 */
export const remuxArguments = (input: string, output: string) =>
  ["-y", "-i", input, "-map", "0:v:0", "-map", "0:a?", "-c", "copy", "-movflags", "+faststart", "-map_metadata", "-1", output];
/** One PNG of frame 10, the frame the thumbnail has always been taken from. */
export const thumbnailArguments = (video: string, output: string) =>
  ["-y", "-i", video, "-vf", "select=eq(n\\,10)", "-frames:v", "1", output];

/** Runs a step and records how long it took, in seconds. */
async function timed<T>(timings: Record<string, number>, name: string, step: () => Promise<T>): Promise<T> {
  const started = performance.now();
  try { return await step(); }
  finally { timings[name] = Math.round((performance.now() - started) / 100) / 10; }
}

export interface RenderTimings { [step: string]: number }
export interface IVideoRenderer { render(props: RenderProps, directory: string, signal: AbortSignal, progress: (percent: number) => void): Promise<{ video: string; thumbnail: string; qa: MediaQa; timings: RenderTimings }> }
export class RemotionVideoRenderer implements IVideoRenderer {
  private bundlePromise: Promise<string> | undefined;
  private bundled() {
    // A failed bundle is forgotten, so the next job tries again instead of failing for the life of the process.
    const promise = this.bundlePromise ??= bundle({ entryPoint: fileURLToPath(new URL("./composition.tsx", import.meta.url)) });
    promise.catch(() => { if (this.bundlePromise === promise) this.bundlePromise = undefined; });
    return promise;
  }
  /** Bundles the composition ahead of the first job, which otherwise waits for it. */
  async prewarm() {
    try { await this.bundled(); }
    catch (error) { process.stderr.write(`Could not prepare the render bundle yet: ${error instanceof Error ? error.message : "unknown error"}.\n`); }
  }
  async renderScene(props: SceneRenderProps, directory: string, signal: AbortSignal) {
    const scene = props.storyboard.scenes.find(item => item.sceneOrder === props.sceneOrder);
    if (!scene) throw new Error("Scene is not in the video snapshot");
    // Seconds each step of this scene took, so an export that is slow shows which step it was.
    const timings: RenderTimings = {};
    const output = join(directory, `scene-${scene.sceneOrder + 1}.mp4`);
    const quality = () => inspectVideo(output, scene.durationFrames / 30, signal, props.storyboard.width, props.storyboard.height, false);
    // FFmpeg makes a scene in a second or two where it can, without drawing each frame in a browser: an AI scene with no text
    // from its own clip (the first encode of those pixels), else a scene with no transition into it from the final video. Should
    // that fail, the scene is drawn as any other.
    const cuts = [
      { from: "clip" as const, args: directSceneArguments(props, props.clips?.[scene.sceneOrder], output, x264Preset) },
      { from: "final" as const, args: finalVideoSceneArguments(props, output, x264Preset) },
    ];
    for (const { from, args } of cuts) {
      if (!args) continue;
      try {
        await timed(timings, "cut", () => processOutput(ffmpeg(), args, signal));
        const qa = await timed(timings, "qa", quality);
        return { video: output, qa, timings, cutFrom: from };
      } catch (error) {
        signal.throwIfAborted();
        delete timings.cut; delete timings.qa;
        process.stderr.write(`Scene ${scene.sceneOrder + 1} could not be cut from its ${from === "clip" ? "clip" : "final video"} (${error instanceof Error ? error.message : "unknown error"}).\n`);
      }
    }
    const serveUrl = await timed(timings, "bundle", () => this.bundled());
    const clipServer = await serveLocalClips({ ...props.clips });
    const { finalVideo: _cutOnly, ...drawn } = props;
    const inputProps = { ...drawn, clips: clipServer.urls };
    const { cancel, cancelSignal } = makeCancelSignal();
    signal.addEventListener("abort", cancel, { once: true });
    const raw = join(directory, `scene-${scene.sceneOrder + 1}-raw.mp4`);
    const browser = await timed(timings, "browser", () => openBrowser("chrome", { browserExecutable: browserExecutable() }));
    try {
      const composition = await timed(timings, "select", () => selectComposition({ serveUrl, id: "APCS-Export-Scene", inputProps, puppeteerInstance: browser }));
      await timed(timings, "frames", () => renderMedia({ composition, serveUrl, inputProps, outputLocation: raw, codec: "h264", pixelFormat: "yuv420p", crf: 20, x264Preset, colorSpace: "bt709",
        muted: true, concurrency: renderConcurrency, puppeteerInstance: browser, cancelSignal }));
      await timed(timings, "mux", () => processOutput(ffmpeg(), remuxArguments(raw, output), signal));
      const qa = await timed(timings, "qa", quality);
      return { video: output, qa, timings, cutFrom: null };
    } finally {
      signal.removeEventListener("abort", cancel);
      await browser.close({ silent: true }).catch(() => {});
      await clipServer.close();
    }
  }
  /**
   * Makes the final video by segments where that is quicker and shows the same frames (see segmentPlan): the plain AI scenes come
   * straight from their clips, the browser draws only the rest. Any other video, or one whose render by segments fails, is
   * drawn whole.
   */
  async render(props: RenderProps, directory: string, signal: AbortSignal, progress: (percent: number) => void) {
    const plan = segmentedRender() ? await this.plan(props, signal) : null;
    if (plan) {
      try { return await this.renderSegments(props, plan, directory, signal, progress); }
      catch (error) {
        signal.throwIfAborted();
        process.stderr.write(`The video could not be made by segments (${error instanceof Error ? error.message : "unknown error"}); drawing it whole.
`);
      }
    }
    return this.renderWhole(props, directory, signal, progress);
  }
  private async plan(props: RenderProps, signal: AbortSignal): Promise<SegmentPlan | null> {
    const found = segmentPlan(props);
    if (!found) return null;
    const plan = { ...found, segments: await Promise.all(found.segments.map(async segment =>
      segment.kind === "clip" ? { ...segment, untaggedColor: await untaggedColor(segment.clip, signal) } : segment)) };
    const music = props.storyboard.videoEdit?.music;
    if (!music || music.muted) return { ...plan, music: null };
    if (!props.music) return null;
    // The track's length matters only when the music loops: FFmpeg plays it once, so it must last as long as the music plays.
    const trackSeconds = music.loop ? await probeSeconds(props.music, signal) : null;
    const mix = musicMix(props.storyboard, props.music, trackSeconds);
    return mix ? { ...plan, music: mix } : null;
  }
  private async renderSegments(props: RenderProps, plan: SegmentPlan, directory: string, signal: AbortSignal, progress: (percent: number) => void) {
    const timings: RenderTimings = {};
    const video = join(directory, "video.mp4");
    const thumbnail = join(directory, "thumbnail.png");
    const drawn: Record<number, string> = {};
    const drawnSegments = plan.segments.flatMap((segment, index) => segment.kind === "drawn" ? [{ segment, index }] : []);
    if (drawnSegments.length > 0) {
      const serveUrl = await timed(timings, "bundle", () => this.bundled());
      const clipServer = await serveLocalClips(props.clips ?? {});
      // The music is mixed by FFmpeg afterwards, so the browser draws the frames only.
      const { music: _mixedLater, ...rest } = props;
      const inputProps = { ...rest, clips: clipServer.urls };
      const { cancel, cancelSignal } = makeCancelSignal();
      signal.addEventListener("abort", cancel, { once: true });
      const browser = await openBrowser("chrome", { browserExecutable: browserExecutable() });
      try {
        const composition = await selectComposition({ serveUrl, id: "APCS-Standard", inputProps, puppeteerInstance: browser });
        signal.throwIfAborted();
        const frames = drawnSegments.reduce((sum, { segment }) => sum + segment.frames, 0);
        let done = 0;
        await timed(timings, "frames", async () => {
          for (const { segment, index } of drawnSegments) {
            // ProRes keeps the drawn frames close to lossless until the single h264 encode of the whole video.
            const output = join(directory, `segment-${index + 1}.mov`);
            await renderMedia({ composition, serveUrl, inputProps, outputLocation: output, codec: "prores", proResProfile: "hq", imageFormat: "jpeg", colorSpace: "bt709",
              frameRange: [segment.start, segment.start + segment.frames - 1], muted: true, concurrency: renderConcurrency, puppeteerInstance: browser, cancelSignal,
              onProgress: p => progress(Math.round((done + p.progress * segment.frames) / frames * 60) + 10) });
            drawn[index] = output;
            done += segment.frames;
          }
        });
      } finally {
        signal.removeEventListener("abort", cancel);
        await browser.close({ silent: true }).catch(() => {});
        await clipServer.close();
      }
    }
    progress(70);
    await timed(timings, "join", () => processOutput(ffmpeg(), joinArguments(props.storyboard, plan, drawn, video, x264Preset), signal));
    progress(80);
    await timed(timings, "thumbnail", () => processOutput(ffmpeg(), thumbnailArguments(video, thumbnail), signal));
    progress(85);
    const qa = await timed(timings, "qa", () => inspectVideo(video, plan.totalFrames / 30, signal, props.storyboard.width, props.storyboard.height, plan.music !== null));
    const fromClips = plan.segments.filter(item => item.kind === "clip");
    process.stdout.write(`Video made by segments: ${fromClips.length} AI scene(s) from their clips (${fromClips.reduce((sum, item) => sum + item.frames, 0)} frames), ${drawnSegments.length} drawn segment(s) (${plan.totalFrames - fromClips.reduce((sum, item) => sum + item.frames, 0)} frames)${plan.music ? ", music mixed" : ""}.
`);
    return { video, thumbnail, qa, timings };
  }
  private async renderWhole(props: RenderProps, directory: string, signal: AbortSignal, progress: (percent: number) => void) {
    const timings: RenderTimings = {};
    const serveUrl = await timed(timings, "bundle", () => this.bundled());
    const clipServer = await serveLocalClips(props.clips ?? {}, props.music);
    const inputProps = { ...props, clips: clipServer.urls, music: clipServer.music };
    const { cancel, cancelSignal } = makeCancelSignal();
    signal.addEventListener("abort", cancel, { once: true });
    const raw = join(directory, "render.mp4");
    const video = join(directory, "video.mp4");
    const thumbnail = join(directory, "thumbnail.png");
    // One browser for the whole render: opening it for each step costs a few seconds every time.
    const browser = await openBrowser("chrome", { browserExecutable: browserExecutable() });
    try {
      const composition = await selectComposition({ serveUrl, id: "APCS-Standard", inputProps, puppeteerInstance: browser });
      signal.throwIfAborted();
      const includesMusic = Boolean(props.storyboard.videoEdit?.music && !props.storyboard.videoEdit.music.muted);
      await timed(timings, "frames", () => renderMedia({ composition, serveUrl, inputProps, outputLocation: raw, codec: "h264", pixelFormat: "yuv420p", crf: 20, x264Preset, colorSpace: "bt709",
        muted: !includesMusic, concurrency: renderConcurrency, puppeteerInstance: browser, cancelSignal, onProgress: p => progress(Math.round(p.progress * 70) + 10) }));
      await timed(timings, "mux", () => processOutput(ffmpeg(), remuxArguments(raw, video), signal));
      await timed(timings, "thumbnail", () => processOutput(ffmpeg(), thumbnailArguments(video, thumbnail), signal));
      progress(85);
      const durationSeconds = (props.storyboard.outputDurationFrames ?? props.storyboard.durationSeconds * 30) / 30;
      const qa = await timed(timings, "qa", () => inspectVideo(video, durationSeconds, signal, props.storyboard.width, props.storyboard.height, includesMusic));
      return { video, thumbnail, qa, timings };
    } finally {
      signal.removeEventListener("abort", cancel);
      await browser.close({ silent: true }).catch(() => {});
      await clipServer.close();
    }
  }
}

/** Whether a clip leaves its colour matrix unsaid, which the composition reads as BT.709 and FFmpeg as BT.601. */
async function untaggedColor(file: string, signal: AbortSignal) {
  const space = (await processOutput(ffprobe(), ["-v", "error", "-select_streams", "v:0", "-show_entries", "stream=color_space", "-of", "csv=p=0", file], signal)).trim();
  return space === "" || space === "unknown" || space === "unspecified";
}

async function probeSeconds(file: string, signal: AbortSignal): Promise<number | null> {
  const seconds = Number((await processOutput(ffprobe(), ["-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", file], signal)).trim());
  return Number.isFinite(seconds) && seconds > 0 ? seconds : null;
}

async function serveLocalClips(clips: Record<number, string>, music?: string) {
  const token = randomUUID();
  const files = new Map<string, string>(Object.entries(clips).map(([order, path]) => [`/${token}/${order}`, path]));
  if (music) files.set(`/${token}/music`, music);
  if (files.size === 0) return { urls: {} as Record<number, string>, music: undefined as string | undefined, close: async () => {} };
  const server = createServer(async (request, response) => {
    const file = files.get(request.url?.split("?")[0] ?? "");
    if (!file || !["GET", "HEAD"].includes(request.method ?? "")) { response.writeHead(404).end(); return; }
    try {
      const info = await stat(file);
      const match = /^bytes=(\d+)-(\d*)$/.exec(request.headers.range ?? "");
      const start = match ? Number(match[1]) : 0;
      const end = match && match[2] ? Math.min(Number(match[2]), info.size - 1) : info.size - 1;
      if (start < 0 || start > end || end >= info.size) { response.writeHead(416).end(); return; }
      response.writeHead(match ? 206 : 200, { "Content-Type": file.endsWith(".mp3") ? "audio/mpeg" : file.endsWith(".wav") ? "audio/wav" : "video/mp4", "Accept-Ranges": "bytes", "Content-Length": end - start + 1,
        ...(match ? { "Content-Range": `bytes ${start}-${end}/${info.size}` } : {}) });
      if (request.method === "HEAD") { response.end(); return; }
      createReadStream(file, { start, end }).pipe(response);
    } catch { response.writeHead(404).end(); }
  });
  await new Promise<void>((resolve, reject) => server.listen(0, "127.0.0.1", () => resolve()).on("error", reject));
  const address = server.address();
  if (!address || typeof address === "string") throw new Error("Could not start local clip server");
  return { urls: Object.fromEntries([...Object.keys(clips)].map(order => [Number(order), `http://127.0.0.1:${address.port}/${token}/${order}`])) as Record<number, string>, music: music ? `http://127.0.0.1:${address.port}/${token}/music` : undefined,
    close: () => new Promise<void>((resolve, reject) => { server.closeAllConnections(); server.close(error => error ? reject(error) : resolve()); }) };
}
