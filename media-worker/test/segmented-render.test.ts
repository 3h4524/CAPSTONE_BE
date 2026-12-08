import assert from "node:assert/strict";
import { test } from "node:test";
import { joinArguments, musicMix, segmentPlan } from "../src/segmented-render";
import type { Storyboard } from "../src/contracts";
import { fixtureBoard, fixtureImage } from "./fixture";

const base = fixtureBoard("tshirt", fixtureImage(), 6);
const ai = (sceneOrder: number) => ({ ...base.scenes[0]!, sceneOrder, generationStrategy: "ai_shot" as const, text: "", durationFrames: 90, trimStartFrames: 6, transition: "none" as const });
const photo = (sceneOrder: number) => ({ ...base.scenes[1]!, sceneOrder, durationFrames: 90, text: "", transition: "none" as const });
const board = (scenes: Storyboard["scenes"], videoEdit: Storyboard["videoEdit"] = null): Storyboard =>
  ({ ...base, mode: "ai_shot", outputDurationFrames: scenes.reduce((sum, scene) => sum + scene.durationFrames, 0), scenes, videoEdit });
const clips = { 0: "c0.mp4", 1: "c1.mp4", 2: "c2.mp4", 3: "c3.mp4" };
const overlay = (startFrame: number, endFrame: number) => ({ id: "o", type: "headline" as const, text: "Sale", startFrame, endFrame, x: .5, y: .5,
  align: "center" as const, preset: "clean" as const, fontScale: .05, textColor: "#FFFFFF", backgroundColor: "#000000" });
const music = (change: Partial<NonNullable<NonNullable<Storyboard["videoEdit"]>["music"]>> = {}) => ({ version: 1 as const, overlays: [],
  music: { trackId: "4f8f2ef8-7cb4-4d37-9b0f-6a6f0b5d4f11", startFrame: 0, sourceOffsetFrames: 0, volume: .8, fadeInFrames: 15, fadeOutFrames: 30, loop: false, muted: false, ...change } });

test("a video of AI scenes only is joined from its clips, with nothing to draw", () => {
  const plan = segmentPlan({ storyboard: board([ai(0), ai(1), ai(2), ai(3)]), clips })!;
  assert.deepEqual(plan.segments.map(item => [item.kind, item.start, item.frames]), [["clip", 0, 90], ["clip", 90, 90], ["clip", 180, 90], ["clip", 270, 90]]);
  assert.equal(plan.totalFrames, 360);
});

test("only the photo motion scenes are drawn, and drawn scenes next to each other are drawn together", () => {
  const plan = segmentPlan({ storyboard: board([ai(0), photo(1), photo(2), ai(3)]), clips })!;
  assert.deepEqual(plan.segments.map(item => [item.kind, item.start, item.frames]), [["clip", 0, 90], ["drawn", 90, 180], ["clip", 270, 90]]);
});

test("an AI scene with a caption, text shown during it, no clip or a transition touching it is drawn", () => {
  const captioned = segmentPlan({ storyboard: board([ai(0), { ...ai(1), text: "Soft cotton" }, ai(2)]), clips })!;
  assert.deepEqual(captioned.segments.map(item => item.kind), ["clip", "drawn", "clip"]);
  const texted = segmentPlan({ storyboard: board([ai(0), ai(1), ai(2)], { version: 1, music: null, overlays: [overlay(100, 120)] }), clips })!;
  assert.deepEqual(texted.segments.map(item => item.kind), ["clip", "drawn", "clip"], "text over frames 100-119 shows during scene 2 only");
  const noClip = segmentPlan({ storyboard: board([ai(0), ai(1)]), clips: { 0: "c0.mp4" } })!;
  assert.deepEqual(noClip.segments.map(item => item.kind), ["clip", "drawn"]);
  // A fade into scene 2 is centred on its boundary with scene 1: it takes the end of scene 1 and the start of scene 2.
  const faded = segmentPlan({ storyboard: board([ai(0), { ...ai(1), transition: "fade", transitionFrames: 12 }, ai(2)]), clips })!;
  assert.deepEqual(faded.segments.map(item => [item.kind, item.start, item.frames]), [["drawn", 0, 180], ["clip", 180, 90]]);
  const cut = segmentPlan({ storyboard: board([ai(0), { ...ai(1), transition: "cut", transitionFrames: 12 }]), clips })!;
  assert.deepEqual(cut.segments.map(item => item.kind), ["clip", "clip"], "a cut is not drawn");
});

test("a video is drawn whole when there is nothing to take from a clip, or no output timeline", () => {
  assert.equal(segmentPlan({ storyboard: board([photo(0), photo(1)]), clips }), null, "photo motion only");
  assert.equal(segmentPlan({ storyboard: { ...board([ai(0), ai(1)]), outputDurationFrames: null }, clips }), null, "planned before the output timeline");
  assert.equal(segmentPlan({ storyboard: { ...board([ai(0), ai(1)]), outputDurationFrames: 200 }, clips }), null, "scenes that do not fill the video");
});

test("the join plays each clip from its trim, cropped to the frame, then the drawn frames, and encodes once", () => {
  const storyboard = board([ai(0), photo(1), ai(2)]);
  const plan = { ...segmentPlan({ storyboard, clips })!, music: null };
  const args = joinArguments(storyboard, plan, { 1: "segment-2.mov" }, "video.mp4", "veryfast");
  assert.deepEqual(args.filter((_, index) => args[index - 1] === "-i"), ["c0.mp4", "segment-2.mov", "c2.mp4"]);
  const filter = args[args.indexOf("-filter_complex") + 1]!.split(";");
  assert.match(filter[0]!, /^\[0:v\]fps=30:round=up,trim=start_frame=6,.*crop=1080:1920:.*trim=end_frame=90,setpts=PTS-STARTPTS\[v0\]$/);
  assert.equal(filter[1], "[1:v]setpts=PTS-STARTPTS,trim=end_frame=90,setsar=1,format=yuv420p[v1]");
  assert.equal(filter[3], "[v0][v1][v2]concat=n=3:v=1:a=0[v]");
  assert.equal(args[args.indexOf("-frames:v") + 1], "270");
  assert.equal(args[args.indexOf("-preset") + 1], "veryfast");
  assert.ok(!args.includes("[a]"), "no music, no sound");
  assert.throws(() => joinArguments(storyboard, plan, {}, "video.mp4"), /not drawn/);
});

test("the music is mixed in the join as the composition plays it", () => {
  const storyboard = board([ai(0), ai(1)], music({ startFrame: 30, sourceOffsetFrames: 45, fadeInFrames: 15, fadeOutFrames: 30 }));
  const mix = musicMix(storyboard, "music.mp3", null)!;
  assert.equal(mix.offsetSeconds, "1.5");
  // It plays from frame 30 to frame 180: 5 seconds, fading out over the last second, then is moved one second on.
  assert.equal(mix.filter, "asetpts=PTS-STARTPTS,aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,volume=0.8,afade=t=in:st=0:d=0.5,"
    + "afade=t=out:st=4:d=1,atrim=end=5,adelay=delays=1000:all=1,apad,atrim=end=6");
  const args = joinArguments(storyboard, { ...segmentPlan({ storyboard, clips })!, music: mix }, {}, "video.mp4");
  assert.deepEqual(args.slice(args.indexOf("music.mp3") - 3, args.indexOf("music.mp3") + 1), ["-ss", "1.5", "-i", "music.mp3"]);
  assert.match(args[args.indexOf("-filter_complex") + 1]!, /;\[2:a\]asetpts=PTS-STARTPTS,.*\[a\]$/);
  assert.ok(args.includes("aac"));
});

test("music FFmpeg would not play the same way sends the video to the whole render", () => {
  const plan = (change: Parameters<typeof music>[0], trackSeconds: number | null = null) => musicMix(board([ai(0), ai(1)], music(change)), "music.mp3", trackSeconds);
  assert.equal(plan({ fadeInFrames: 100, fadeOutFrames: 100 }), null, "fades that overlap");
  assert.equal(plan({ loop: true }), null, "a loop with a track of unknown length");
  assert.equal(plan({ loop: true }, 5), null, "a loop with a track shorter than the video");
  assert.ok(plan({ loop: true }, 6), "a loop that never comes round");
  assert.equal(plan({ loop: true, sourceOffsetFrames: 60 }, 7), null, "a loop that comes round after the offset");
  assert.equal(plan({ muted: true }), null, "muted music is not mixed");
});
