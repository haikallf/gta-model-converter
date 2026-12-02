/**
 * Pure scene-graph model of the viewer. No three.js import here: this module is
 * unit-testable in vitest and mirrors what the glTF exporter emits.
 *
 * glTF contract (from VehicleForge.Preview GltfExporter):
 * - node names are SA frame names; meshes are bound rigidly to their node
 * - material extras: { paintChannel?: "Primary" | "Secondary" }
 */

export type PaintChannel = "Primary" | "Secondary" | "None";

export interface SceneNode {
  name: string;
  children: SceneNode[];
  /** Meshes attached to this node (name -> material index). */
  meshes: SceneMesh[];
}

export interface SceneMesh {
  name: string;
  materialName: string;
  paintChannel: PaintChannel;
  /** Number of triangles, for the info panel. */
  triangles: number;
}

export interface ModelStats {
  nodes: number;
  meshes: number;
  triangles: number;
  materials: number;
  textures: number;
  paintMaterials: number;
}

/** A group of nodes the part tree shows and toggles (derived from node names). */
export interface PartGroup {
  /** Node name shown in the tree. */
  name: string;
  visible: boolean;
  state: "intact" | "damaged";
  tag: PartTag;
}

export type PartTag =
  | "chassis"
  | "wheel"
  | "door"
  | "bonnet"
  | "boot"
  | "bumper"
  | "light"
  | "glass"
  | "misc";

/** Classify a node name into a part tag for tree grouping/icons. */
export function classifyPart(name: string): PartTag {
  const n = name.toLowerCase();
  if (n.startsWith("wheel") || n === "wheel") return "wheel";
  if (n.startsWith("door")) return "door";
  if (n.startsWith("bonnet") || n.startsWith("hood")) return "bonnet";
  if (n.startsWith("boot") || n.startsWith("trunk")) return "boot";
  if (n.startsWith("bump")) return "bumper";
  if (n.includes("light")) return "light";
  if (n.includes("windscreen") || n.includes("windshield") || n.includes("glass")) return "glass";
  if (n.includes("chassis") || n === "body") return "chassis";
  return "misc";
}

/** Is this node name a low-detail (LOD) variant the tree should group under "Detail"? */
export function isLod(name: string): boolean {
  const n = name.toLowerCase();
  return n.endsWith("_vlo") || n.endsWith("_lod") || n.includes("_l1") || n.includes("_l2") || n.includes("_l3");
}

/** Is this node name a damaged variant (`_dam`)? */
export function isDamaged(name: string): boolean {
  return name.toLowerCase().endsWith("_dam");
}

/**
 * SA frame naming: an intact part is `<base>_dummy` or `<base>_ok`, the damaged
 * variant is `<base>_dam`. Returns the shared base name so the viewer can pair
 * an intact part with its damaged counterpart.
 */
export function variantBaseName(name: string): string {
  return name.replace(/_(dam|ok|dummy|vlo)$/i, "");
}

/**
 * Pair the damaged variants with their intact counterparts.
 * Returns a map from damaged node name to the intact node name (empty when the
 * part has no intact counterpart, in which case it is always visible).
 */
export function pairDamageVariants(names: string[]): Map<string, string> {
  const byBase = new Map<string, string[]>();
  for (const name of names) {
    const base = variantBaseName(name);
    const list = byBase.get(base) ?? [];
    list.push(name);
    byBase.set(base, list);
  }

  const pairs = new Map<string, string>();
  for (const [base, group] of byBase) {
    const damaged = group.filter(isDamaged);
    if (damaged.length === 0) continue;
    const intact = group.find((n) => !isDamaged(n) && !isLod(n));
    for (const d of damaged) {
      pairs.set(d, intact ?? "");
    }
  }

  return pairs;
}

/** A collapsible group in the part tree. */
export interface PartTreeGroup {
  /** Display name of the group, e.g. "Bonnet" for bonnet_dummy + bonnet_dam. */
  label: string;
  /** All node names in this group, in file order. */
  members: string[];
  /** True when the group holds more than one variant of the same part. */
  multiVariant: boolean;
}

const GROUP_LABELS: Record<PartTag, string> = {
  chassis: "Chassis",
  wheel: "Wheels",
  door: "Doors",
  bonnet: "Bonnet & Boot",
  boot: "Bonnet & Boot",
  bumper: "Bumpers",
  light: "Lights",
  glass: "Glass",
  misc: "Misc",
};

/** Merge two tree groups when they share a sidebar section. */
function mergeKeyFor(tag: PartTag): PartTag {
  if (tag === "boot") return "bonnet";
  return tag;
}

/**
 * Group part names into collapsible tree groups: by part tag first (Wheels,
 * Doors, Bumpers, ...) and by variant base second, so bonnet_dummy and
 * bonnet_dam sit together under one expandable node.
 */
export function groupParts(
  names: string[],
  variantBase: (name: string) => string = variantBaseName,
): PartTreeGroup[] {
  const byVariant = new Map<string, string[]>();
  const order: string[] = [];
  for (const name of names) {
    const base = variantBase(name);
    if (!byVariant.has(base)) {
      byVariant.set(base, []);
      order.push(base);
    }
    byVariant.get(base)!.push(name);
  }

  // Group the variant bases under their part tag, keeping first-appearance order.
  const tagOrder: PartTag[] = [];
  const byTag = new Map<PartTag, { label: string; members: string[] }>();
  for (const base of order) {
    const tag = mergeKeyFor(classifyPart(base));
    const primary = base === "wheel" ? "wheel" : classifyPart(base);
    const key = mergeKeyFor(primary);
    if (!byTag.has(key)) {
      tagOrder.push(key);
      byTag.set(key, { label: GROUP_LABELS[key] ?? key, members: [] });
    }
    byTag.get(key)!.members.push(...byVariant.get(base)!);
  }

  return tagOrder.map((tag) => {
    const entry = byTag.get(tag)!;
    // Within a tag, multi-variant parts get their own subgroup via the base name;
    // single parts stay flat. We expose the tag group; per-part expansion comes
    // from grouping members by variant base at render time.
    return {
      label: entry.label,
      members: entry.members,
      multiVariant: entry.members.some((n) => variantBase(n) !== n),
    };
  });
}


/** Build the flat part list from node names for the part tree UI. */
export function buildPartList(nodes: SceneNode[]): PartGroup[] {
  const out: PartGroup[] = [];
  const seen = new Set<string>();
  const walk = (list: SceneNode[]) => {
    for (const n of list) {
      if (!seen.has(n.name)) {
        seen.add(n.name);
        out.push({
          name: n.name,
          visible: true,
          state: isDamaged(n.name) ? "damaged" : "intact",
          tag: classifyPart(n.name),
        });
      }
      walk(n.children);
    }
  };
  walk(nodes);
  return out;
}

export function computeStats(model: {
  nodes: SceneNode[];
  materials: { name: string; paintChannel: PaintChannel; textures: string[] }[];
  textures: string[];
}): ModelStats {
  let meshes = 0;
  let triangles = 0;
  let paintMaterials = 0;
  const countNodes = (list: SceneNode[]): number =>
    list.reduce((acc, n) => acc + 1 + countNodes(n.children), 0);

  const walk = (list: SceneNode[]) => {
    for (const n of list) {
      for (const m of n.meshes) {
        meshes++;
        triangles += m.triangles;
      }
      walk(n.children);
    }
  };
  walk(model.nodes);
  for (const mat of model.materials) {
    if (mat.paintChannel === "Primary" || mat.paintChannel === "Secondary") paintMaterials++;
  }

  return {
    nodes: countNodes(model.nodes),
    meshes,
    triangles,
    materials: model.materials.length,
    textures: model.textures.length,
    paintMaterials,
  };
}

/** Parse a hex colour string (#rgb or #rrggbb) to normalized rgb. Invalid input yields null. */
export function parseHexColor(hex: string): [number, number, number] | null {
  const m = /^#?([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(hex.trim());
  if (!m) return null;
  const h = m[1];
  const digits = h.length === 3 ? h.split("").map((c) => c + c).join("") : h;
  return [0, 2, 4].map((i) => parseInt(digits.slice(i, i + 2), 16) / 255) as [number, number, number];
}

/** Default SA-ish palette for the paint colour test. */
export const DEFAULT_PAINTS: Record<"Primary" | "Secondary", string> = {
  Primary: "#3F4B5B",
  Secondary: "#20242A",
};

/** The paint skin the preview shows (M8 L7 livery preview). */
export type LiveryMode = "original" | "neutral";

/**
 * Whether the colour pickers can tint the shown skin.
 *
 * The game tints the paint through the colour indices; a skin whose colour is
 * BAKED into the texture ignores that tint — exactly what the pickers must
 * reproduce. The repaintable base (the neutralized skin the conversion
 * produces) always tints.
 */
export function canTintSkin(
  options: { bakedPaint: boolean; mode: LiveryMode; tintableByDefault?: boolean },
): boolean {
  if (options.mode === "neutral") return true;
  if (options.bakedPaint) return false;
  return options.tintableByDefault ?? true;
}
