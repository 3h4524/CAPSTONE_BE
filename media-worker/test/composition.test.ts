import assert from "node:assert/strict";
import { test } from "node:test";
import { getSceneFrame, getShotImageGeometry, getTransitionFrameStyle, inWindow, sceneWindows, type StandardVideoScene, type VideoTransition } from "@apcs/video-composition";

const scene: StandardVideoScene = {
  mockupId: "asset", sceneOrder: 0, durationFrames: 90,
  crop: { x: 0, y: 0, width: 1, height: 1 }, endCrop: { x: .1, y: .1, width: .8, height: .8 },
  motion: "zoom", transition: "cut", text: "",
};

test("shared composition interpolates the same crop at first middle and final frames", () => {
  assert.deepEqual(getSceneFrame(scene, 0).crop, scene.crop);
  assert.deepEqual(getSceneFrame(scene, 89).crop, scene.endCrop);
  assert.equal(getSceneFrame(scene, 44.5).crop.width, .9);
});

test("custom first and last keyframes interpolate framing on one source image", () => {
  const startCrop = { x: .08, y: .12, width: .82, height: .76 };
  const endCrop = { x: .2, y: .15, width: .62, height: .68 };
  const custom = { ...scene, mockupId: "approved-keyframe", crop: startCrop, endCrop };

  assert.equal(custom.mockupId, "approved-keyframe");
  assert.deepEqual(getSceneFrame(custom, 0).crop, startCrop);
  assert.deepEqual(getSceneFrame(custom, 89).crop, endCrop);
  assert.deepEqual(getSceneFrame(custom, 44.5).crop, {
    x: .14, y: .135, width: .72, height: .72,
  });
  const firstGeometry = getShotImageGeometry(custom, { url: "same-image", width: 1200, height: 1600 }, 0);
  const lastGeometry = getShotImageGeometry(custom, { url: "same-image", width: 1200, height: 1600 }, 89);
  assert.equal(firstGeometry.mode, "crop");
  assert.equal(lastGeometry.mode, "crop");
  assert.notDeepEqual(firstGeometry, lastGeometry);
});

test("crop geometry maps the editor viewport exactly to the output canvas", () => {
  const custom = {
    ...scene,
    crop: { x: .2, y: .1, width: .6, height: .75 },
    endCrop: { x: .2, y: .1, width: .6, height: .75 },
  };
  const geometry = getShotImageGeometry(
    custom,
    { url: "portrait-keyframe", width: 768, height: 1376 },
    0,
    { width: 1080, height: 1920 }
  );

  assert.deepEqual(geometry, {
    mode: "crop",
    width: 1800,
    height: 2560,
    left: -360,
    top: -256,
  });
});

test("contain_gentle keeps contain layout while applying a bounded scale", () => {
  const contained = { ...scene, motion: "contain_gentle" };
  assert.equal(getShotImageGeometry(contained, { url: "asset", width: 1200, height: 800 }, 0).mode, "contain");
  assert.equal(getSceneFrame(contained, 0).containScale, .97);
  assert.equal(getSceneFrame(contained, 89).containScale, 1);
});

test("scene imagery stays fully visible and transitions are applied only at scene boundaries", () => {
  assert.equal(getSceneFrame({ ...scene, transition: "fade" }, 0).opacity, 1);
  assert.equal(getTransitionFrameStyle("fade", 0, 12, "incoming").opacity, 0);
  assert.equal(getTransitionFrameStyle("fade", 11, 12, "incoming").opacity, 1);
  assert.equal(getTransitionFrameStyle("fade", 0, 12, "outgoing").opacity, 1);
  assert.equal(getTransitionFrameStyle("fade", 11, 12, "outgoing").opacity, 1);
});

test("transition frame styles cover every effect and None/cut add no effect", () => {
  const transitions: VideoTransition[] = ["none", "cut", "fade", "swipe", "zoom", "flash", "whip_pan", "blur"];
  for (const transition of transitions) {
    const start = getTransitionFrameStyle(transition, 0, 12, "incoming");
    const middle = getTransitionFrameStyle(transition, 6, 12, "incoming");
    const end = getTransitionFrameStyle(transition, 11, 12, "incoming");
    if (transition === "none" || transition === "cut") {
      assert.deepEqual(start, { opacity: 1, transform: "none", clipPath: "none", filter: "none", flashOpacity: 0 });
      assert.deepEqual(middle, start);
      assert.deepEqual(end, start);
    } else {
      assert.notDeepEqual(start, middle, `${transition} changes through the overlap`);
      assert.notDeepEqual(middle, end, `${transition} reaches its finished state`);
      assert.equal(getTransitionFrameStyle(transition, 6, 12, "outgoing").opacity >= 0, true);
    }
  }
  assert.match(getTransitionFrameStyle("swipe", 0, 12, "incoming").clipPath, /100%/);
  // The flash peaks on the scene boundary and is gone before the overlap ends: the same curve the browser preview plays.
  assert.ok(Math.abs(getTransitionFrameStyle("flash", 0, 12, "incoming").flashOpacity - .88) < 1e-9);
  assert.ok(getTransitionFrameStyle("flash", 6, 12, "incoming").flashOpacity < .2);
  assert.equal(getTransitionFrameStyle("flash", 11, 12, "incoming").flashOpacity, 0);
  assert.equal(getTransitionFrameStyle("whip_pan", 0, 12, "incoming").transform, "translateX(100%)");
  assert.equal(getTransitionFrameStyle("blur", 0, 12, "incoming").filter, "blur(14px)");
});

test("a transition is centred on the boundary between two scenes, as the timeline editor shows it", () => {
  // Three scenes of 90 frames; a swipe of 12 frames into the second, a fade of 13 into the third.
  const [first, second, third] = sceneWindows([
    { durationFrames: 90, transition: "none", transitionFrames: 0 },
    { durationFrames: 90, transition: "swipe", transitionFrames: 12 },
    { durationFrames: 90, transition: "fade", transitionFrames: 13 },
  ]);
  // Each scene's own frames stay where they were: the video is as long as before.
  assert.deepEqual([first!.start, second!.start, third!.start], [0, 90, 180]);
  // Half before the boundary, the rest after: frames 84-95, then 174-186 (six before, seven after).
  assert.deepEqual(second!.transitionIn, { start: 84, frames: 12 });
  assert.deepEqual(third!.transitionIn, { start: 174, frames: 13 });
  assert.deepEqual(first!.transitionOut, second!.transitionIn);
  // A scene is drawn from the start of the transition into it to the end of the one out of it.
  assert.deepEqual([first!.from, first!.until], [0, 96]);
  assert.deepEqual([second!.from, second!.until], [84, 187]);
  assert.deepEqual([third!.from, third!.until], [174, 270]);
  assert.ok(inWindow(second!.transitionIn, 84) && inWindow(second!.transitionIn, 95));
  assert.ok(!inWindow(second!.transitionIn, 83) && !inWindow(second!.transitionIn, 96));
});

test("no transition, a cut, and the first scene have no transition window", () => {
  const windows = sceneWindows([
    { durationFrames: 60, transition: "fade", transitionFrames: 12 },
    { durationFrames: 60, transition: "cut", transitionFrames: 12 },
    { durationFrames: 60, transition: "none", transitionFrames: 12 },
  ]);
  for (const window of windows) {
    assert.equal(window.transitionIn.frames, 0);
    assert.equal(window.transitionOut.frames, 0);
    assert.deepEqual([window.from, window.until], [window.start, window.start + window.durationFrames]);
  }
});

test("a transition window never starts before the video", () => {
  const [, second] = sceneWindows([{ durationFrames: 4 }, { durationFrames: 60, transition: "blur", transitionFrames: 20 }]);
  assert.equal(second!.transitionIn.start, -6);
  assert.equal(second!.from, 0);
});
