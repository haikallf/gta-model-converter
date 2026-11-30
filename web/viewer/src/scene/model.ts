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
