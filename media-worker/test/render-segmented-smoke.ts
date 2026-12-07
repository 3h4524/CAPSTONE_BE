// Renders the same videos whole and by segments, and checks that they show the same frames and play the same sound.
// Run: npx tsx test/render-segmented-smoke.ts
import { mkdir, readFile, writeFile } from "node:fs/promises";
import { resolve, join } from "node:path";
import ffmpeg from "ffmpeg-static";
import ffprobe from "ffprobe-static";
import { RemotionVideoRenderer } from "../src/renderer";
import { processOutput } from "../src/process";
import { fixtureBoard, fixtureImage } from "./fixture";
import { pngSource } from "../src/media-files";
import type { RenderProps, Storyboard } from "../src/contracts";

process.env.FFMPEG_PATH ??= ffmpeg!;
process.env.FFPROBE_PATH ??= ffprobe.path;
const run = (args: string[]) => processOutput(process.env.FFMPEG_PATH!, args, AbortSignal.timeout(300_000));
const directory = resolve("artifacts", "segmented-smoke");
await mkdir(directory, { recursive: true });
const image = fixtureImage();
const sourceImage = join(directory, "source.png");
await writeFile(sourceImage, image);
// Clips that change every frame, at the 24 fps the AI providers deliver, so a frame out of place shows. Each has its own colours,
// mixed in RGB as a real clip is encoded: shifting the hue in YUV makes colours no RGB picture has, which the browser clips and
// FFmpeg keeps.
const mixes = ["", ",colorchannelmixer=rr=0:rg=1:gg=0:gb=1:bb=0:br=1", ",colorchannelmixer=rr=0:rb=1:gg=0:gr=1:bb=0:bg=1", ",colorchannelmixer=rr=.5:rg=.5:gg=.7:gb=.3"];
const clips: Record<number, string> = {};
// Clip 1 says it is BT.709 and clip 2 BT.601; clips 0 and 3 say nothing, as a plain FFmpeg encode.
const tags: Record<number, string[]> = {
  1: ["-vf", "scale=out_color_matrix=bt709", "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709"],
  2: ["-colorspace", "smpte170m", "-color_primaries", "smpte170m", "-color_trc", "smpte170m"],
};
for (const order of [0, 1, 2, 3]) {
  clips[order] = join(directory, `clip-${order}.mp4`);
  await run(["-y", "-f", "lavfi", "-i", `testsrc2=size=720x1280:rate=24:duration=6${mixes[order]}`, ...(tags[order] ?? []), "-pix_fmt", "yuv420p", "-c:v", "libx264", clips[order]!]);
}
const musicFile = join(directory, "music.wav");
await run(["-y", "-f", "lavfi", "-i", "sine=frequency=440:duration=20:sample_rate=48000", "-af", "volume=0.5,aformat=channel_layouts=stereo", musicFile]);

const base = fixtureBoard("tshirt", image, 12);
const ai = (sceneOrder: number) => ({ ...base.scenes[0]!, sceneOrder, generationStrategy: "ai_shot" as const, text: "", durationFrames: 90, trimStartFrames: 7, transition: "none" as const, transitionFrames: 0 });
const photo = (sceneOrder: number, text = "") => ({ ...base.scenes[1]!, sceneOrder, durationFrames: 90, text, transition: "none" as const, transitionFrames: 0, motion: "zoom" as const });
const board = (scenes: Storyboard["scenes"], videoEdit: Storyboard["videoEdit"] = null): Storyboard =>
  ({ ...base, mode: "ai_shot", outputDurationFrames: 360, scenes, videoEdit });
const music = { trackId: "4f8f2ef8-7cb4-4d37-9b0f-6a6f0b5d4f11", startFrame: 20, sourceOffsetFrames: 45, volume: .7, fadeInFrames: 30, fadeOutFrames: 45, loop: false, muted: false };
const cases: { name: string; storyboard: Storyboard; music?: string }[] = [
  { name: "ai-only", storyboard: board([ai(0), ai(1), ai(2), ai(3)]) },
  { name: "mixed-music", storyboard: board([ai(0), photo(1), { ...ai(2), aiCropPosition: { x: .2, y: .7 } }, photo(3, "Soft cotton")],
    { version: 1, music, overlays: [{ id: "o", type: "headline", text: "Sale", startFrame: 100, endFrame: 150, x: .5, y: .3, align: "center", preset: "clean", fontScale: .05, textColor: "#FFFFFF", backgroundColor: "#000000" }] }), music: musicFile },
  { name: "transition", storyboard: board([ai(0), { ...ai(1), transition: "fade", transitionFrames: 12 }, ai(2), photo(3)]) },
];

const renderer = new RemotionVideoRenderer();
const source = pngSource(image, base.scenes[0]!.sourceHash);
const samples = async (file: string) => {
  const raw = join(directory, "audio.f32"); await run(["-y", "-i", file, "-vn", "-f", "f32le", "-ac", "1", "-ar", "48000", raw]);
  const buffer = await readFile(raw); return new Float32Array(buffer.buffer, buffer.byteOffset, buffer.byteLength / 4);
};
let failed = false;
for (const item of cases) {
  const props: RenderProps = { storyboard: item.storyboard, sources: { [base.scenes[0]!.mockupId]: source }, clips, music: item.music };
  const results = {} as Record<"whole" | "segments", Awaited<ReturnType<RemotionVideoRenderer["render"]>>>;
  for (const way of ["whole", "segments"] as const) {
    process.env.SEGMENTED_RENDER = way === "whole" ? "off" : "on";
    const out = join(directory, item.name, way);
    await mkdir(out, { recursive: true });
    const started = performance.now();
    results[way] = await renderer.render(props, out, AbortSignal.timeout(600_000), () => {});
    process.stdout.write(`${item.name} ${way}: ${((performance.now() - started) / 1000).toFixed(1)} s ${JSON.stringify(results[way].timings)} qa=${results[way].qa.codec}/${results[way].qa.pixelFormat}/${results[way].qa.durationSeconds}s/audio=${results[way].qa.hasAudio}\n`);
  }
  const log = join(directory, item.name, "psnr.log");
  await run(["-y", "-i", results.whole.video, "-i", results.segments.video, "-lavfi", `psnr=stats_file='${log.replace(/\\/g, "/").replace(":", "\\:")}'`, "-f", "null", "-"]);
  const psnr = (await readFile(log, "utf8")).trim().split("\n").map(line => { const value = /psnr_avg:(\S+)/.exec(line)![1]!; return value === "inf" ? Infinity : Number(value); });
  const worst = psnr.reduce((low, value, frame) => value < low.value ? { value, frame } : low, { value: Infinity, frame: -1 });
  process.stdout.write(`${item.name}: ${psnr.length} frames compared, worst PSNR ${worst.value.toFixed(1)} dB at frame ${worst.frame}, mean ${(psnr.filter(Number.isFinite).reduce((a, b) => a + b, 0) / Math.max(1, psnr.filter(Number.isFinite).length)).toFixed(1)} dB\n`);
  if (psnr.length !== 360 || worst.value < 30) failed = true;
  if (item.music) {
    const [a, b] = [await samples(results.whole.video), await samples(results.segments.video)];
    const length = Math.min(a.length, b.length);
    let difference = 0, energy = 0;
    // Remotion and FFmpeg may start the sound a few samples apart: compare the loudness of each 10 ms instead of each sample.
    for (let at = 0; at + 480 <= length; at += 480) {
      let ra = 0, rb = 0;
      for (let i = at; i < at + 480; i++) { ra += a[i]! * a[i]!; rb += b[i]! * b[i]!; }
      difference += Math.abs(Math.sqrt(ra / 480) - Math.sqrt(rb / 480)); energy += Math.sqrt(ra / 480);
    }
    process.stdout.write(`${item.name}: audio ${a.length} vs ${b.length} samples, loudness differs by ${(difference / energy * 100).toFixed(1)}%\n`);
    if (Math.abs(a.length - b.length) > 2048 || difference / energy > .05) failed = true;
  }
}
process.stdout.write(failed ? "Segmented smoke FAILED\n" : "Segmented smoke passed\n");
process.exitCode = failed ? 1 : 0;
