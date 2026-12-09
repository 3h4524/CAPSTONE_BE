// Renders frames around a transition with Remotion and checks it is centred on the scene boundary, as the timeline editor plays
// it: a 12-frame swipe into a scene that starts at frame 90 runs from frame 84 to 95. Run with `npx tsx test/render-transition-smoke.ts`.
import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { mkdir } from "node:fs/promises";
import { join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { spawnSync } from "node:child_process";
import ffmpeg from "ffmpeg-static";
import { bundle } from "@remotion/bundler";
import { renderStill, selectComposition } from "@remotion/renderer";
import { pngSource } from "../src/media-files";
import { fixtureBoard, fixtureImage } from "./fixture";

const directory = resolve("artifacts", "transition-smoke");
await mkdir(directory, { recursive: true });
// Two pictures whose garment differs in red: 50 in the first scene, 150 in the second.
const first = fixtureImage(0), second = fixtureImage(4);
const base = fixtureBoard("tshirt", first, 6);
const ids = ["fdc00975-356a-4340-857f-a1fa2c273241", "51200975-356a-4340-857f-a1fa2c273241"];
const board = { ...base, outputDurationFrames: 180, transitionOverlapFrames: 0, scenes: base.scenes.map((scene, index) => ({
  ...scene, mockupId: ids[index]!, durationFrames: 90, text: "", transition: index ? "swipe" as const : "none" as const, transitionFrames: index ? 12 : 0 })) };
const hash = (image: Buffer) => createHash("sha256").update(image).digest("hex");
const inputProps = { storyboard: board, clips: {}, sources: { [ids[0]!]: pngSource(first, hash(first)), [ids[1]!]: pngSource(second, hash(second)) } };

const serveUrl = await bundle({ entryPoint: fileURLToPath(new URL("../src/composition.tsx", import.meta.url)) });
const composition = await selectComposition({ serveUrl, id: "APCS-Standard", inputProps });
/** The red of one pixel of a frame of the video: 50 is the first scene's garment, 150 the second's. */
async function red(frame: number, x: number) {
  const output = join(directory, `frame-${frame}.png`);
  await renderStill({ composition, serveUrl, inputProps, frame, output, overwrite: true });
  const pixel = spawnSync(ffmpeg!, ["-v", "error", "-i", output, "-vf", `crop=1:1:${x}:960`, "-f", "rawvideo", "-pix_fmt", "rgb24", "-"]);
  return pixel.stdout[0]!;
}
const isFirst = (value: number) => Math.abs(value - 50) < 12, isSecond = (value: number) => Math.abs(value - 150) < 12;
const left = 300, right = 800;
const checks: [number, number, (value: number) => boolean, string][] = [
  [83, left, isFirst, "before the transition: the first scene alone"],
  [88, left, isSecond, "the swipe has started before the boundary: the second scene shows on the left"],
  [88, right, isFirst, "the first scene is still playing on the right"],
  [91, right, isFirst, "after the boundary the first scene stays, frozen on its last frame, under the swipe"],
  [96, right, isSecond, "after the transition: the second scene alone"],
];
for (const [frame, x, expected, what] of checks) {
  const value = await red(frame, x);
  process.stdout.write(`frame ${frame} x=${x}: red ${value} (${what})\n`);
  assert.ok(expected(value), `frame ${frame} at x=${x} has red ${value}: ${what}`);
}
process.stdout.write("The transition is centred on the boundary.\n");
