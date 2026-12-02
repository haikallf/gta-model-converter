import { describe, expect, it } from "vitest";
import {
  buildPartList,
  canTintSkin,
  classifyPart,
  computeStats,
  groupParts,
  isDamaged,
  isLod,
  pairDamageVariants,
  parseHexColor,
  variantBaseName,
  type SceneNode,
} from "../src/scene/model.js";

function node(name: string, children: SceneNode[] = [], meshes: SceneNode["meshes"] = []): SceneNode {
  return { name, children, meshes };
}

describe("classifyPart", () => {
  it("classifies wheels, doors and chassis", () => {
    expect(classifyPart("wheel_lf_dummy")).toBe("wheel");
    expect(classifyPart("door_rf")).toBe("door");
    expect(classifyPart("chassis")).toBe("chassis");
    expect(classifyPart("bump_front_dummy")).toBe("bumper");
    expect(classifyPart("headlights")).toBe("light");
    expect(classifyPart("windscreen")).toBe("glass");
    expect(classifyPart("exhaust")).toBe("misc");
  });

  it("is case-insensitive", () => {
    expect(classifyPart("WHEEL_LB_DUMMY")).toBe("wheel");
  });
});

describe("isLod / isDamaged", () => {
  it("detects LOD suffixes", () => {
    expect(isLod("chassis_vlo")).toBe(true);
    expect(isLod("body_lod")).toBe(true);
    expect(isLod("chassis")).toBe(false);
  });

  it("detects damaged variants", () => {
    expect(isDamaged("door_lf_dam")).toBe(true);
    expect(isDamaged("door_lf")).toBe(false);
    expect(isDamaged("damager")).toBe(false);
  });
});

describe("buildPartList", () => {
  it("walks the tree and dedupes names", () => {
    const tree = [
      node("chassis", [
        node("wheel_lf_dummy"),
        node("wheel_rf_dummy"),
        node("door_lf_dam"),
      ]),
      node("wheel", [], []),
    ];
    const parts = buildPartList(tree);
    expect(parts.map((p) => p.name)).toEqual([
      "chassis",
      "wheel_lf_dummy",
      "wheel_rf_dummy",
      "door_lf_dam",
      "wheel",
    ]);
    expect(parts.find((p) => p.name === "door_lf_dam")?.state).toBe("damaged");
    expect(parts.find((p) => p.name === "chassis")?.tag).toBe("chassis");
  });
});

describe("computeStats", () => {
  it("counts nodes, meshes, triangles and paint materials", () => {
    const tree = [
      node("a", [node("a_child")], [
        { name: "m1", materialName: "mat", paintChannel: "Primary", triangles: 10 },
        { name: "m2", materialName: "mat2", paintChannel: "None", triangles: 5 },
      ]),
    ];
    const stats = computeStats({
      nodes: tree,
      materials: [
        { name: "mat", paintChannel: "Primary", textures: ["t"] },
        { name: "mat2", paintChannel: "None", textures: [] },
        { name: "mat3", paintChannel: "Secondary", textures: ["t", "u"] },
      ],
      textures: ["t", "u"],
    });
    expect(stats).toEqual({
      nodes: 2,
      meshes: 2,
      triangles: 15,
      materials: 3,
      textures: 2,
      paintMaterials: 2,
    });
  });
});

describe("parseHexColor", () => {
  it("parses 6-digit hex", () => {
    expect(parseHexColor("#3F4B5B")).toEqual([0x3f / 255, 0x4b / 255, 0x5b / 255]);
  });

  it("parses 3-digit hex", () => {
    expect(parseHexColor("#fff")).toEqual([1, 1, 1]);
  });

  it("rejects invalid input", () => {
    expect(parseHexColor("#12")).toBeNull();
    expect(parseHexColor("red")).toBeNull();
    expect(parseHexColor("")).toBeNull();
  });
});

describe("variantBaseName", () => {
  it("strips the SA variant suffixes", () => {
    expect(variantBaseName("door_lf_dummy")).toBe("door_lf");
    expect(variantBaseName("door_lf_ok")).toBe("door_lf");
    expect(variantBaseName("door_lf_dam")).toBe("door_lf");
    expect(variantBaseName("chassis_vlo")).toBe("chassis");
  });

  it("leaves names without a suffix untouched", () => {
    expect(variantBaseName("chassis")).toBe("chassis");
  });
});

describe("pairDamageVariants", () => {
  it("pairs a damaged variant with its intact counterpart", () => {
    const names = ["door_lf_dummy", "door_lf_dam", "bonnet_dummy", "bonnet_dam"];
    const pairs = pairDamageVariants(names);
    expect(pairs.get("door_lf_dam")).toBe("door_lf_dummy");
    expect(pairs.get("bonnet_dam")).toBe("bonnet_dummy");
  });

  it("pairs _ok with _dam", () => {
    const pairs = pairDamageVariants(["exhaust_ok", "exhaust_dam"]);
    expect(pairs.get("exhaust_dam")).toBe("exhaust_ok");
  });

  it("reports an empty counterpart when no intact variant exists", () => {
    const pairs = pairDamageVariants(["spoiler_dam"]);
    expect(pairs.get("spoiler_dam")).toBe("");
  });

  it("ignores parts without a damaged variant", () => {
    const pairs = pairDamageVariants(["chassis_dummy"]);
    expect(pairs.size).toBe(0);
  });
});

describe("groupParts", () => {
  it("groups wheels together under one label", () => {
    const groups = groupParts(["wheel_lf_dummy", "wheel_rf_dummy", "chassis_dummy"]);
    const wheels = groups.find((g) => g.label === "Wheels");
    expect(wheels?.members).toEqual(["wheel_lf_dummy", "wheel_rf_dummy"]);
  });

  it("merges bonnet and boot into one group", () => {
    const groups = groupParts(["bonnet_dummy", "boot_dummy"]);
    const group = groups.find((g) => g.label === "Bonnet & Boot");
    expect(group?.members).toEqual(["bonnet_dummy", "boot_dummy"]);
  });

  it("keeps the first-appearance order of groups", () => {
    const groups = groupParts(["door_lf_dummy", "chassis", "wheel_lf_dummy"]);
    expect(groups.map((g) => g.label)).toEqual(["Doors", "Chassis", "Wheels"]);
  });

  it("marks a group holding a variant family", () => {
    const groups = groupParts(["bonnet_dummy", "bonnet_dam"]);
    const group = groups.find((g) => g.label === "Bonnet & Boot");
    expect(group?.multiVariant).toBe(true);
  });

  it("does not mark a group of plain parts", () => {
    const groups = groupParts(["chassis", "wheel_lf_dummy"]);
    expect(groups.find((g) => g.label === "Chassis")?.multiVariant).toBe(false);
  });
});

describe("canTintSkin", () => {
  it("tints a normal (untinted) skin", () => {
    expect(canTintSkin({ bakedPaint: false, mode: "original" })).toBe(true);
  });

  it("does not tint a baked skin — the game cannot either", () => {
    expect(canTintSkin({ bakedPaint: true, mode: "original" })).toBe(false);
  });

  it("tints the repaintable base even when the source was baked", () => {
    expect(canTintSkin({ bakedPaint: true, mode: "neutral" })).toBe(true);
  });
});
