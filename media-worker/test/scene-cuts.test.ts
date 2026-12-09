import assert from "node:assert/strict";
import { test } from "node:test";
import { sceneCutArguments, sceneCutWindows } from "../src/scene-cuts";
import { fixtureBoard } from "./fixture";

const base = fixtureBoard();
const board = { ...base, durationSeconds: 6, outputDurationFrames: 180,
  scenes: [0, 1, 2].map(sceneOrder => ({ ...base.scenes[0]!, sceneOrder, durationFrames: 60, transition: "none" as const })) };

test("scene cuts remove half of a 0.4 second transition from each adjacent scene", () => {
  const faded = { ...board, scenes: board.scenes.map((scene, i) => i === 1 ? { ...scene, transition: "fade" as const, transitionFrames: 12 } : scene) };
  assert.deepEqual(sceneCutWindows(faded), [
    { sceneOrder: 0, startFrame: 0, durationFrames: 54, trimmedStartFrames: 0, trimmedEndFrames: 6 },
    { sceneOrder: 1, startFrame: 66, durationFrames: 54, trimmedStartFrames: 6, trimmedEndFrames: 0 },
    { sceneOrder: 2, startFrame: 120, durationFrames: 60, trimmedStartFrames: 0, trimmedEndFrames: 0 },
  ]);
});

test("a middle scene loses both transitions and odd frame counts leave no transition frame", () => {
  const faded = { ...board, scenes: board.scenes.map((scene, i) => ({ ...scene, transition: "blur" as const, transitionFrames: i === 2 ? 9 : 12 })) };
  assert.deepEqual(sceneCutWindows(faded), [
    { sceneOrder: 0, startFrame: 0, durationFrames: 54, trimmedStartFrames: 0, trimmedEndFrames: 6 },
    { sceneOrder: 1, startFrame: 66, durationFrames: 50, trimmedStartFrames: 6, trimmedEndFrames: 4 },
    { sceneOrder: 2, startFrame: 125, durationFrames: 55, trimmedStartFrames: 5, trimmedEndFrames: 0 },
  ]);
});

for (const transition of ["none", "cut"] as const) test(`${transition} keeps every scene frame even with a saved transition duration`, () => {
  const cuts = sceneCutWindows({ ...board, scenes: board.scenes.map(scene => ({ ...scene, transition, transitionFrames: 12 })) });
  assert.deepEqual(cuts.map(cut => [cut.startFrame, cut.durationFrames]), [[0, 60], [60, 60], [120, 60]]);
});

for (const transition of ["fade", "swipe", "zoom", "flash", "whip_pan", "blur"] as const) test(`${transition} excludes the same centred transition window`, () => {
  const cuts = sceneCutWindows({ ...board, scenes: board.scenes.map(scene => ({ ...scene, transition, transitionFrames: 12 })) });
  assert.deepEqual(cuts.map(cut => [cut.startFrame, cut.durationFrames]), [[0, 54], [66, 48], [126, 54]]);
});

test("one scene keeps its beginning and end and does not apply source trims twice", () => {
  const single = { ...board, outputDurationFrames: 60, scenes: [{ ...board.scenes[0]!, trimStartFrames: 60, trimEndFrames: 30, transition: "fade" as const, transitionFrames: 12 }] };
  assert.deepEqual(sceneCutWindows(single), [{ sceneOrder: 0, startFrame: 0, durationFrames: 60, trimmedStartFrames: 0, trimmedEndFrames: 0 }]);
});

test("legacy overlap cuts follow the frames actually rendered instead of assuming centred transitions", () => {
  const legacy = { ...board, outputDurationFrames: null, transitionOverlapFrames: 12,
    scenes: board.scenes.slice(0, 2).map(scene => ({ ...scene, durationFrames: 96, generationStrategy: "ai_shot" as const })) };
  assert.deepEqual(sceneCutWindows(legacy).map(cut => [cut.startFrame, cut.durationFrames]), [[0, 84], [96, 84]]);
  const standard = { ...legacy, scenes: legacy.scenes.map(scene => ({ ...scene, motion: "static" as const, generationStrategy: "standard" as const, transition: "fade" as const })) };
  assert.deepEqual(sceneCutWindows(standard).map(cut => [cut.startFrame, cut.durationFrames]), [[8, 76], [92, 80]]);
});

test("invalid or entirely transition-covered scenes fail instead of rendering a replacement", () => {
  assert.throws(() => sceneCutWindows({ ...board, scenes: [] }), /Invalid scene timeline/);
  assert.throws(() => sceneCutWindows({ ...board, scenes: [board.scenes[0]!, board.scenes[0]!] }), /Invalid scene timeline/);
  assert.throws(() => sceneCutWindows({ ...board, scenes: [{ ...board.scenes[0]!, durationFrames: 0 }] }), /Invalid scene timeline/);
  assert.throws(() => sceneCutWindows({ ...board, outputDurationFrames: 2,
    scenes: board.scenes.slice(0, 2).map(scene => ({ ...scene, durationFrames: 1, transition: "fade" as const, transitionFrames: 12 })) }), /no frames outside/);
});

test("all scene cuts decode the approved video once with frame-accurate ranges and no audio", () => {
  const args = sceneCutArguments("approved.mp4", sceneCutWindows(board), ["one.mp4", "two.mp4", "three.mp4"]);
  assert.equal(args.filter(arg => arg === "-i").length, 1);
  assert.equal(args[args.indexOf("-i") + 1], "approved.mp4");
  assert.match(args[args.indexOf("-filter_complex") + 1]!, /trim=start_frame=60:end_frame=120,setpts=PTS-STARTPTS\[v1\]/);
  assert.equal(args.filter(arg => arg === "-an").length, 3);
  assert.ok(!args.includes("copy"), "a stream copy would start at a keyframe instead of the requested scene frame");
  assert.throws(() => sceneCutArguments("approved.mp4", sceneCutWindows(board), []), /Missing scene cut output/);
});
