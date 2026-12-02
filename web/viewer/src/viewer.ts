import * as THREE from "three";
import { OrbitControls } from "three/examples/jsm/controls/OrbitControls.js";
  import type { PaintChannel } from "./scene/model.js";
  import { DEFAULT_PAINTS, parseHexColor, canTintSkin, type LiveryMode } from "./scene/model.js";

  export type ViewerLightPreset = "studio" | "outdoor" | "top";

  /** Camera presets for the viewer toolbar (11-ui-revamp-plan.md §4.3). */
  export type CameraPreset = "front" | "side" | "top" | "three-quarter" | "frame" | "reset";

  export interface ViewerToggles {
    wireframe: boolean;
    textures: boolean;
    normals: boolean;
    bones: boolean;
    boundingBox: boolean;
    groundShadow: boolean;
    grid: boolean;
    /** Show the damaged (`_dam`) variants of parts that also have an intact version. */
    damaged: boolean;
  }

  export type { LiveryMode };

export const DEFAULT_TOGGLES: ViewerToggles = {
  wireframe: false,
  textures: true,
  normals: false,
  bones: false,
  boundingBox: false,
  groundShadow: true,
  grid: true,
  damaged: false,
};

/** Callbacks the host page provides; the renderer never touches the DOM. */
export interface ViewerHost {
  onStats?: (fps: number) => void;
  onLoaded?: (payload: LoadedInfo) => void;
  onError?: (message: string) => void;
  onPick?: (partName: string | null) => void;
}

export interface LoadedInfo {
  triangles: number;
  materials: number;
  textures: number;
  nodes: number;
  paintMaterials: number;
  warnings: string[];
}

/**
 * three.js wrapper around a single GLB. Only displays what the exporter gives:
 * no business logic lives here.
 */
export class Viewer {
  readonly renderer: THREE.WebGLRenderer;
  readonly scene = new THREE.Scene();
  readonly camera: THREE.PerspectiveCamera;
  readonly controls: OrbitControls;

  private readonly host: ViewerHost;
  private readonly grid: THREE.GridHelper;
  private bonesHelper: THREE.SkeletonHelper | null = null;
  private boxHelper: THREE.Box3Helper | null = null;
  private shadowPlane: THREE.Mesh | null = null;
  private normalsMaterial: THREE.MeshNormalMaterial | null = null;
  private model: THREE.Group | null = null;
  private toggles: ViewerToggles = { ...DEFAULT_TOGGLES };
  private lights: THREE.Object3D[] = [];
  private rafId = 0;
  private frames = 0;
  private fpsTime = performance.now();
  private disposed = false;

  /**
   * Render-on-demand (11-ui-revamp-plan.md S7.3): the loop only draws when
   * something changed (camera, model, setting). The camera damping keeps the
   * view dirty until it settles.
   */
  private needsRender = true;
  private dirtyUntil = 0;

  /** Adaptive pixel ratio (S7.3): steps down when frames are slow. */
  private pixelRatioCap = 2;
  private currentPixelRatio = 2;
  private frameTimes: number[] = [];
  private lastFrameAt = 0;

  /** Eased camera move (M16). */
  private cameraTween: {
    fromPos: THREE.Vector3;
    toPos: THREE.Vector3;
    fromTarget: THREE.Vector3;
    toTarget: THREE.Vector3;
    start: number;
    duration: number;
  } | null = null;
  private lastSlowAt = 0;
  private lastFastAt = 0;

  constructor(canvas: HTMLCanvasElement, host: ViewerHost = {}) {
    this.host = host;
    this.renderer = new THREE.WebGLRenderer({ canvas, antialias: true, alpha: true });
    this.currentPixelRatio = Math.min(window.devicePixelRatio, 2);
    this.pixelRatioCap = this.currentPixelRatio;
    this.renderer.setPixelRatio(this.currentPixelRatio);

    this.camera = new THREE.PerspectiveCamera(45, 1, 0.1, 500);
    this.camera.position.set(3, 2, 4);

    this.controls = new OrbitControls(this.camera, canvas);
    this.controls.enableDamping = true;
    this.controls.dampingFactor = 0.08;

    this.grid = new THREE.GridHelper(8, 8, 0x666666, 0x333333);
    (this.grid.material as THREE.Material).transparent = true;
    (this.grid.material as THREE.Material).opacity = 0.6;
    this.scene.add(this.grid);
    this.grid.visible = this.toggles.grid;

    this.setLightPreset("studio");
    this.resize();

    // Pause the loop when the page or the window is hidden (S7.3).
    document.addEventListener("visibilitychange", this.onVisibilityChange);
    this.loop();
  }

  /** Mark the view dirty: the next frame is drawn. */
  invalidate(durationMs = 0): void {
    this.needsRender = true;
    if (durationMs > 0) {
      this.dirtyUntil = Math.max(this.dirtyUntil, performance.now() + durationMs);
    }
  }

  /** Cap the device pixel ratio (Settings > Pixel-ratio cap). */
  setPixelRatioCap(cap: "auto" | "1" | "1.5" | "2"): void {
    this.pixelRatioCap = cap === "auto" ? Math.min(window.devicePixelRatio, 2) : Number(cap);
    this.currentPixelRatio = Math.min(this.pixelRatioCap, Math.min(window.devicePixelRatio, 2));
    this.renderer.setPixelRatio(this.currentPixelRatio);
    this.invalidate();
  }

  private onVisibilityChange = (): void => {
    if (document.hidden) {
      this.needsRender = false;
      return;
    }
    this.invalidate();
  };

  resize(): void {
    const canvas = this.renderer.domElement;
    const w = canvas.clientWidth || canvas.parentElement?.clientWidth || 800;
    const h = canvas.clientHeight || canvas.parentElement?.clientHeight || 600;
    this.renderer.setSize(w, h, false);
    this.camera.aspect = w / Math.max(h, 1);
    this.camera.updateProjectionMatrix();
  }

  async loadGlb(url: string): Promise<LoadedInfo> {
    const { GLTFLoader } = await import("three/examples/jsm/loaders/GLTFLoader.js");
    const loader = new GLTFLoader();
    const gltf = await loader.loadAsync(url).catch((err: unknown) => {
      const msg = err instanceof Error ? err.message : String(err);
      this.host.onError?.(`Could not load model: ${msg}`);
      throw err;
    });

    this.clear();
    this.model = gltf.scene;
    this.scene.add(this.model);

    let triangles = 0;
    let materials = new Set<THREE.Material>();
    let textures = new Set<THREE.Texture>();
    const paintMaterialNames = new Set<string>();
    const nodes = countNodes(gltf.scene);

    gltf.scene.traverse((obj) => {
      const mesh = obj as THREE.Mesh;
      if (mesh.isMesh !== true) return;
      const geom = mesh.geometry as THREE.BufferGeometry;
      const count = geom.index ? geom.index.count / 3 : geom.attributes.position.count / 3;
      triangles += Math.floor(count);

      // Keep the exact material value (single or array) so toggles can restore it.
      mesh.userData.originalMaterial = mesh.material;

      const mats = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
      for (const mat of mats) {
        materials.add(mat);
        // Paint detection: the exporter writes material extras as { paintChannel }.
        const extras = mat.userData as { paintChannel?: string };
        const channel = extras?.paintChannel;
        if (channel === "Primary" || channel === "Secondary") {
          paintMaterialNames.add(mat.uuid);
          mat.userData.paintChannel = channel;
          // Remember the untinted colour: the baked skin must render with it.
          if (!mat.userData.baseColor) {
            mat.userData.baseColor = (mat as THREE.MeshStandardMaterial).color.clone();
          }
        }
        for (const v of Object.values(mat)) {
          if (v && (v as THREE.Texture).isTexture) textures.add(v as THREE.Texture);
        }
      }
      mesh.castShadow = true;
      mesh.receiveShadow = true;
    });

    this.applyPaint(DEFAULT_PAINTS);
    this.frameModel();
    this.applyToggles(this.toggles);

    const info: LoadedInfo = {
      triangles,
      materials: materials.size,
      textures: textures.size,
      nodes,
      paintMaterials: paintMaterialNames.size,
      warnings: (gltf.parser?.json?.extensionsUsed ?? []).length > 0
        ? ["glTF uses extensions: " + gltf.parser.json.extensionsUsed.join(", ")]
        : [],
    };
    this.host.onLoaded?.(info);
    return info;
  }

  clear(): void {
    if (this.model) {
      this.scene.remove(this.model);
      disposeTree(this.model);
      this.model = null;
    }
    this.controls.target.set(0, 0, 0);
  }

  /** The loaded glTF scene, or null before/after load. */
  /** Model bounding-box size in scene units (metres for GTA assets). */
  getModelSize(): { x: number; y: number; z: number } | null {
    if (!this.model) return null;
    const box = new THREE.Box3().setFromObject(this.model);
    if (box.isEmpty()) return null;
    const size = box.getSize(new THREE.Vector3());
    return { x: size.x, y: size.y, z: size.z };
  }

  getModel(): THREE.Group | null {
    return this.model;
  }

  /** Auto-frame: fit camera so the whole model is visible. */
  frameModel(): void {
    if (!this.model) return;
    const box = new THREE.Box3().setFromObject(this.model);
    if (box.isEmpty()) return;
    const size = box.getSize(new THREE.Vector3());
    const center = box.getCenter(new THREE.Vector3());
    const radius = Math.max(size.length() / 2, 0.001);
    const dist = radius / Math.sin((this.camera.fov * Math.PI) / 360);

    // Damping would fight the reposition: the controls keep an internal spherical
    // state that update() restores. Disable it for the framing step.
    const damping = this.controls.enableDamping;
    this.controls.enableDamping = false;
    this.controls.update();

    const dir = this.camera.position.clone().sub(this.controls.target).normalize();
    this.camera.position.copy(center).addScaledVector(dir, dist * 1.15);
    this.camera.near = Math.max(dist / 1000, 0.001);
    this.camera.far = dist * 100;
    this.camera.updateProjectionMatrix();
    this.controls.target.copy(center);
    this.controls.update();
    this.controls.enableDamping = damping;

    this.updateBoxHelper(box);
  }

  /**
   * Camera presets (11-ui-revamp-plan.md S4.3): front, side, top, three-quarter
   * and frame. The move is eased in the render loop (M16) - no DOM animation.
   */
  setCameraPreset(preset: CameraPreset): void {
    if (!this.model) {
      this.frameModel();
      return;
    }

    const box = new THREE.Box3().setFromObject(this.model);
    if (box.isEmpty()) {
      this.frameModel();
      return;
    }

    const size = box.getSize(new THREE.Vector3());
    const center = box.getCenter(new THREE.Vector3());
    const radius = Math.max(size.length() / 2, 0.001);
    const dist = radius / Math.sin((this.camera.fov * Math.PI) / 360);
    const d = dist * 1.15;

    let dir: THREE.Vector3;
    switch (preset) {
      case "front": dir = new THREE.Vector3(0, 0, 1); break;
      case "side": dir = new THREE.Vector3(1, 0, 0); break;
      case "top": dir = new THREE.Vector3(0, 1, 0.001); break;
      case "three-quarter": dir = new THREE.Vector3(0.7, 0.35, 1); break;
      default: dir = this.camera.position.clone().sub(this.controls.target).normalize(); break;
    }
    dir.normalize();

    this.cameraTween = {
      fromPos: this.camera.position.clone(),
      toPos: center.clone().addScaledVector(dir, d),
      fromTarget: this.controls.target.clone(),
      toTarget: center.clone(),
      start: performance.now(),
      duration: 420,
    };
    this.needsRender = true;
  }

  setLightPreset(preset: ViewerLightPreset): void {
    this.invalidate();
    for (const light of this.lights) this.scene.remove(light);
    this.lights = [];
    const add = (light: THREE.Light, x: number, y: number, z: number) => {
      light.position.set(x, y, z);
      this.scene.add(light);
      this.lights.push(light);
    };

    if (preset === "studio") {
      add(new THREE.DirectionalLight(0xffffff, 2.2), 4, 6, 4);
      add(new THREE.DirectionalLight(0xffffff, 0.8), -4, 3, -4);
      this.scene.add(new THREE.AmbientLight(0xffffff, 0.5));
      this.renderer.shadowMap.enabled = true;
    } else if (preset === "outdoor") {
      add(new THREE.DirectionalLight(0xfff4e0, 2.4), 5, 8, 3);
      this.scene.add(new THREE.AmbientLight(0xd0d8e0, 0.8));
      this.renderer.shadowMap.enabled = true;
    } else {
      add(new THREE.DirectionalLight(0xffffff, 2.0), 0, 10, 0);
      this.scene.add(new THREE.AmbientLight(0xffffff, 0.3));
    }
    this.ensureShadowPlane();
  }

  private ensureShadowPlane(): void {
    if (this.shadowPlane) return;
    const geo = new THREE.PlaneGeometry(20, 20);
    const mat = new THREE.ShadowMaterial({ opacity: 0.3 });
    this.shadowPlane = new THREE.Mesh(geo, mat);
    this.shadowPlane.rotation.x = -Math.PI / 2;
    this.shadowPlane.receiveShadow = true;
    this.shadowPlane.position.y = -0.001;
    this.scene.add(this.shadowPlane);
  }

  setToggles(next: Partial<ViewerToggles>): void {
    this.invalidate();
    this.toggles = { ...this.toggles, ...next };
    this.applyToggles(this.toggles);
  }

  getToggles(): ViewerToggles {
    return { ...this.toggles };
  }

  private applyToggles(t: ViewerToggles): void {
    this.grid.visible = t.grid;
    if (this.shadowPlane) this.shadowPlane.visible = t.groundShadow;
    if (!this.model) return;

    // Damaged variants are hidden by default; the intact part stays visible.
    this.applyDamageState(t.damaged);

    this.model.traverse((obj) => {
      const mesh = obj as THREE.Mesh;
      if (mesh.isMesh !== true) return;

      const original = mesh.userData.originalMaterial as THREE.Material | THREE.Material[] | undefined;
      const current = mesh.material;
      const currentMats = Array.isArray(current) ? current : [current];

      // Normals view replaces the material; otherwise restore the original one.
      if (t.normals) {
        if (!this.normalsMaterial) {
          this.normalsMaterial = new THREE.MeshNormalMaterial({ flatShading: true });
        }
        this.normalsMaterial.wireframe = t.wireframe;
        mesh.material = this.normalsMaterial;
        return;
      }

      if (original !== undefined) {
        mesh.material = original;
      }

      const mats = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
      for (const mat of mats) {
        const std = mat as THREE.MeshStandardMaterial;
        if (std.wireframe !== undefined) std.wireframe = t.wireframe;
      }

      // Textures on/off: swap the map reference, remembering the original per mesh.
      const saved = mesh.userData.savedMaps as Map<THREE.Material, THREE.Texture | null> | undefined;
      for (const mat of mats) {
        const std = mat as THREE.MeshStandardMaterial;
        if (!std.map) continue;
        if (t.textures) {
          if (saved?.has(mat)) {
            const tex = saved.get(mat) ?? null;
            std.map = tex;
            std.needsUpdate = true;
          }
        } else {
          if (!saved) {
            const map = new Map<THREE.Material, THREE.Texture | null>();
            for (const m of mats) map.set(m, (m as THREE.MeshStandardMaterial).map ?? null);
            mesh.userData.savedMaps = map;
          }
          std.map = null;
          std.needsUpdate = true;
        }
      }
    });

    if (this.bonesHelper) this.bonesHelper.visible = t.bones;
    if (this.boxHelper) this.boxHelper.visible = t.boundingBox;
  }

  setBonesVisible(v: boolean): void {
    this.invalidate();
    if (!this.bonesHelper && this.model) {
      const helper = new THREE.SkeletonHelper(this.model);
      this.scene.add(helper);
      this.bonesHelper = helper;
    }
    if (this.bonesHelper) this.bonesHelper.visible = v;
  }

  private updateBoxHelper(box: THREE.Box3): void {
    if (this.boxHelper) {
      this.scene.remove(this.boxHelper);
      this.boxHelper.dispose();
    }
    const helper = new THREE.Box3Helper(box, 0x888888);
    (helper.material as THREE.Material).transparent = true;
    (helper.material as THREE.Material).opacity = 0.8;
    this.scene.add(helper);
    this.boxHelper = helper;
    helper.visible = this.toggles.boundingBox;
  }

  /** Paint colour test: tint materials carrying paint extras. */
  applyPaint(colors: { Primary?: string; Secondary?: string }): void {
    this.invalidate();
    if (!this.model) return;
    // Remember the choice: switching the livery skin re-applies it.
    this.paintColors = { ...this.paintColors, ...colors };
    const primary = parseHexColor(this.paintColors.Primary ?? DEFAULT_PAINTS.Primary);
    const secondary = parseHexColor(this.paintColors.Secondary ?? DEFAULT_PAINTS.Secondary);
    this.model.traverse((obj) => {
      const mesh = obj as THREE.Mesh;
      if (mesh.isMesh !== true) return;
      const mats = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
      for (const mat of mats) {
        const std = mat as THREE.MeshStandardMaterial;
        const channel = std.userData?.paintChannel as PaintChannel | undefined;
        if (channel === "Primary" && primary) {
          // M8 L7: on a BAKED skin the colour pickers do nothing — that is
          // what the game does (the texture overrides the tint). They work on
          // a tintable skin and on the repaintable base.
          if (canTintSkin({ bakedPaint: !this.canTintPaint, mode: this.liveryMode })) {
            std.color.setRGB(primary[0], primary[1], primary[2]);
          } else {
            std.color.copy((std.userData.baseColor as THREE.Color | undefined) ?? std.color);
          }
        } else if (channel === "Secondary" && secondary) {
          if (canTintSkin({ bakedPaint: !this.canTintPaint, mode: this.liveryMode })) {
            std.color.setRGB(secondary[0], secondary[1], secondary[2]);
          } else {
            std.color.copy((std.userData.baseColor as THREE.Color | undefined) ?? std.color);
          }
        }
      }
    });
  }

  /**
   * M8 L7: the paint-as-livery preview. "neutral" swaps every paint material's
   * diffuse map for the supplied repaintable skin (a data URL) so the colour
   * pickers tint it live — what Los Santos Customs will do in-game. "original"
   * restores the baked skin. Only the paint-channel materials are touched.
   */
  applyLivery(mode: LiveryMode, neutralDataUrl?: string, textureName?: string): void {
    this.invalidate();
    if (!this.model) return;

    if (mode === "original" || !neutralDataUrl) {
      this.model.traverse((obj) => this.restoreLiveryMap(obj as THREE.Mesh));
      this.liveryMode = "original";
      // The baked skin renders untinted again.
      this.applyPaint(this.paintColors);
      return;
    }

    // The neutral skin texture is loaded once and shared by every paint material.
    if (!this.neutralSkin || this.neutralSkinName !== (textureName ?? "")) {
      this.neutralSkin?.dispose();
      this.neutralSkin = null;
      new THREE.TextureLoader().load(
        neutralDataUrl,
        (tex) => {
          tex.flipY = false; // glTF UVs, same convention as the exported maps
          tex.colorSpace = THREE.SRGBColorSpace;
          this.neutralSkin = tex;
          this.neutralSkinName = textureName ?? "";
          if (this.liveryMode === "neutral") {
            // The mode may already be set (async load): re-apply.
            this.applyLivery("neutral", neutralDataUrl, textureName);
          }
        },
        undefined,
        () => this.host.onError?.("The repaintable skin could not be loaded."),
      );
    }

    this.liveryMode = "neutral";
    this.model.traverse((obj) => {
      const mesh = obj as THREE.Mesh;
      if (mesh.isMesh !== true) return;
      const mats = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
      for (const mat of mats) {
        const std = mat as THREE.MeshStandardMaterial;
        const channel = std.userData?.paintChannel as PaintChannel | undefined;
        if (channel !== "Primary" && channel !== "Secondary") continue;
        if (!std.userData.liveryOriginalMap) {
          std.userData.liveryOriginalMap = std.map;
        }
        if (this.neutralSkin) {
          std.map = this.neutralSkin;
          std.needsUpdate = true;
        }
      }
    });

    // The repaintable base takes the picker's colour right away.
    this.applyPaint(this.paintColors);
  }

  private liveryMode: LiveryMode = "original";
  private neutralSkin: THREE.Texture | null = null;
  private neutralSkinName = "";
  private paintColors: { Primary?: string; Secondary?: string } = {};

  /**
   * Whether the game's colour tint can show through the paint at all.
   * Default true (a normal, tintable model). The app sets it false for a
   * car whose paint is baked into the texture: the pickers then do nothing on
   * the baked skin — exactly like the game — and only work once the
   * repaintable base is shown.
   */
  setPaintTintable(tintable: boolean): void {
    this.canTintPaint = tintable;
    this.applyPaint(this.paintColors);
  }

  private canTintPaint = true;

  private restoreLiveryMap(mesh: THREE.Mesh): void {
    if (mesh.isMesh !== true) return;
    const mats = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
    for (const mat of mats) {
      const std = mat as THREE.MeshStandardMaterial;
      if (std.userData.liveryOriginalMap !== undefined) {
        std.map = std.userData.liveryOriginalMap as THREE.Texture | null;
        std.userData.liveryOriginalMap = undefined;
        std.needsUpdate = true;
      }
    }
  }

  /**
   * M8 L6: dirt preview. The in-game shader multiplies the diffuse by a grunge
   * dirt map scaled by `dirtLevel`; the preview does the same: a procedural
   * grunge texture (splotches + streaks) is multiplied onto every material's
   * diffuse map, its density and darkness driven by the level. 0 = clean,
   * 1 = filthy. Untextured materials fall back to a colour darkening.
   */
  applyDirt(level: number): void {
    this.invalidate();
    if (!this.model) return;
    const clamped = Math.min(1, Math.max(0, level));

    if (clamped === 0) {
      // Restore: the clean maps and colours come back.
      this.model.traverse((obj) => this.applyDirtToMesh(obj as THREE.Mesh, 0));
      return;
    }

    // The composite is baked per level bucket: the canvas work is too heavy
    // for every slider tick.
    const bucket = Math.max(1, Math.round(clamped * 4));
    if (this.dirtBucket !== bucket) {
      this.dirtBucket = bucket;
      this.dirtTexture = buildDirtTexture(bucket / 4);
    }

    this.model.traverse((obj) => this.applyDirtToMesh(obj as THREE.Mesh, bucket / 4));
  }

  private dirtTexture: THREE.Texture | null = null;
  private dirtBucket = 0;

  private applyDirtToMesh(mesh: THREE.Mesh, level: number): void {
    if (mesh.isMesh !== true) return;
    const mats = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
    for (const mat of mats) {
      const std = mat as THREE.MeshStandardMaterial;
      if (!std.userData.cleanColor) {
        std.userData.cleanColor = std.color.clone();
      }
      const clean = std.userData.cleanColor as THREE.Color;

      if (level === 0) {
        if (std.userData.hadDirtMap) {
          std.map = std.userData.cleanMap as THREE.Texture | null;
          std.userData.hadDirtMap = false;
        }
        std.color.copy(clean);
        std.needsUpdate = true;
        continue;
      }

      if (std.map) {
        // Save the clean map once; swap in the dirt-composited clone. The
        // composite is rebuilt when the level changed (the bucket id).
        const bucket = Math.round(level * 4);
        if (!std.userData.cleanMap) {
          std.userData.cleanMap = std.map;
        }
        if (std.userData.dirtBucket !== bucket || !std.userData.dirtMap) {
          std.userData.dirtMap = compositeDirt(std.userData.cleanMap as THREE.Texture, this.dirtTexture!, level);
          std.userData.dirtBucket = bucket;
        }
        std.map = std.userData.dirtMap as THREE.Texture;
        std.userData.hadDirtMap = true;
        // The map carries the grunge; the colour tint adds level-scaled body.
        const grunge = 0.25 * level;
        std.color.setRGB(
          clean.r * (1 - grunge),
          clean.g * (1 - grunge * 0.95),
          clean.b * (1 - grunge * 0.9),
        );
      } else {
        // Untextured: colour-only approximation.
        const grunge = 0.55 * level;
        std.color.setRGB(
          clean.r * (1 - grunge),
          clean.g * (1 - grunge * 0.93),
          clean.b * (1 - grunge * 0.85),
        );
      }

      std.needsUpdate = true;
    }
  }

  /**
   * SA ships an intact and a damaged variant of the same part. The game swaps
   * them; the preview must too: with the toggle on, the damaged variant replaces
   * the intact one instead of drawing both overlapping.
   */
  private applyDamageState(showDamaged: boolean): void {
    if (!this.model) return;
    const intactByBase = new Map<string, THREE.Object3D[]>();
    const damagedNodes: { node: THREE.Object3D; base?: string }[] = [];

    this.model.traverse((obj) => {
      const state = obj.userData?.vfPartState as string | undefined;
      const variantBase = obj.userData?.vfVariantBase as string | undefined;
      if (state === "Intact" && variantBase) {
        const list = intactByBase.get(variantBase) ?? [];
        list.push(obj);
        intactByBase.set(variantBase, list);
      }
      if (state === "Damaged") damagedNodes.push({ node: obj, base: variantBase });
    });

    const damagedBases = new Set<string>();
    for (const { base } of damagedNodes) {
      if (base) damagedBases.add(base);
    }

    for (const [base, nodes] of intactByBase) {
      // Only swap when a damaged variant exists for this part.
      const swapped = showDamaged && damagedBases.has(base);
      for (const n of nodes) n.visible = !swapped;
    }

    for (const { node, base } of damagedNodes) {
      // A damaged variant with no intact counterpart stays visible in both modes.
      const hasIntact = base ? intactByBase.has(base) : false;
      node.visible = showDamaged || !hasIntact;
    }
  }

  /** Show/hide a part by node name; returns true if any node changed. */
  setPartVisible(name: string, visible: boolean): boolean {
    this.invalidate();
    if (!this.model) return false;
    let changed = false;
    this.model.traverse((obj) => {
      if (obj.name === name) {
        obj.visible = visible;
        changed = true;
      }
    });
    return changed;
  }

  /** Highlight a part by name (emissive lift + outline color), or clear with null. */
  highlightPart(name: string | null): void {
    this.invalidate();
    if (!this.model) return;
    this.model.traverse((obj) => {
      const mesh = obj as THREE.Mesh;
      if (mesh.isMesh !== true) return;
      const selected = name !== null && obj.name === name;
      const mats = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
      for (const mat of mats) {
        const std = mat as THREE.MeshStandardMaterial;
        std.emissive?.setHex(selected ? 0x222222 : 0x000000);
      }
    });
  }

  /**
   * Adaptive pixel ratio (S7.3): p95 above 20 ms steps the ratio down to 1.5
   * then 1; sustained headroom steps it back up.
   */
  private trackFrameTime(now: number): void {
    if (this.lastFrameAt > 0) {
      this.frameTimes.push(now - this.lastFrameAt);
      if (this.frameTimes.length > 60) this.frameTimes.shift();
    }
    this.lastFrameAt = now;
    if (this.frameTimes.length < 60) return;

    const sorted = [...this.frameTimes].sort((a, b) => a - b);
    const p95 = sorted[Math.floor(sorted.length * 0.95)];

    if (p95 > 20) {
      this.lastSlowAt = this.lastSlowAt || now;
      this.lastFastAt = 0;
      if (now - this.lastSlowAt > 1000 && this.currentPixelRatio > 1) {
        this.currentPixelRatio = this.currentPixelRatio > 1.5 ? 1.5 : 1;
        this.renderer.setPixelRatio(this.currentPixelRatio);
        this.lastSlowAt = 0;
        this.frameTimes = [];
      }
      return;
    }

    if (p95 < 14) {
      this.lastFastAt = this.lastFastAt || now;
      this.lastSlowAt = 0;
      const ceiling = Math.min(this.pixelRatioCap, Math.min(window.devicePixelRatio, 2));
      if (now - this.lastFastAt > 5000 && this.currentPixelRatio < ceiling) {
        this.currentPixelRatio = this.currentPixelRatio < 1.5 ? 1.5 : ceiling;
        this.renderer.setPixelRatio(this.currentPixelRatio);
        this.lastFastAt = 0;
        this.frameTimes = [];
      }
      return;
    }

    this.lastSlowAt = 0;
    this.lastFastAt = 0;
  }

  /** Ease the camera towards the tween target (ease-in-out cubic). */
  private applyCameraTween(now: number): void {
    const t = this.cameraTween;
    if (!t) return;
    const raw = Math.min(1, (now - t.start) / t.duration);
    const e = raw < 0.5 ? 4 * raw * raw * raw : 1 - Math.pow(-2 * raw + 2, 3) / 2;
    this.camera.position.lerpVectors(t.fromPos, t.toPos, e);
    this.controls.target.lerpVectors(t.fromTarget, t.toTarget, e);
    this.controls.update();
    if (raw >= 1) {
      this.cameraTween = null;
      this.needsRender = false;
    }
  }

  dispose(): void {
    this.disposed = true;
    cancelAnimationFrame(this.rafId);
    this.clear();
    this.neutralSkin?.dispose();
    this.neutralSkin = null;
    this.controls.dispose();
    this.renderer.dispose();
  }

  private loop = (): void => {
    if (this.disposed) return;
    this.rafId = requestAnimationFrame(this.loop);

    // Render on demand: only draw when the view is dirty (S7.3).
    if (document.hidden) return;
    const now = performance.now();
    let damping = this.controls.update();
    if (this.cameraTween) {
      this.applyCameraTween(now);
      damping = true;
    }
    if (now < this.dirtyUntil) this.needsRender = true;
    if (!this.needsRender && !damping) return;
    this.needsRender = false;

    this.renderer.render(this.scene, this.camera);
    this.frames++;
    this.trackFrameTime(now);
    if (now - this.fpsTime >= 1000) {
      this.host.onStats?.(Math.round((this.frames * 1000) / (now - this.fpsTime)));
      this.frames = 0;
      this.fpsTime = now;
    }
  };
}

function countNodes(root: THREE.Object3D): number {
  let n = 0;
  root.traverse(() => n++);
  return n;
}

/** Tileable grunge noise (value noise, two octaves), 0..1. */
function grungeAt(x: number, y: number, seed: number): number {
  const hash = (ix: number, iy: number): number => {
    let h = ix * 374761393 + iy * 668265263 + seed * 1442695040;
    h = (h ^ (h >>> 13)) * 1274126177;
    return ((h ^ (h >>> 16)) >>> 0) / 4294967295;
  };
  const smooth = (t: number) => t * t * (3 - 2 * t);
  const valueNoise = (px: number, py: number): number => {
    const ix = Math.floor(px), iy = Math.floor(py);
    const fx = smooth(px - ix), fy = smooth(py - iy);
    const a = hash(ix, iy), b = hash(ix + 1, iy), c = hash(ix, iy + 1), d = hash(ix + 1, iy + 1);
    return a * (1 - fx) * (1 - fy) + b * fx * (1 - fy) + c * (1 - fx) * fy + d * fx * fy;
  };
  return valueNoise(x, y) * 0.6 + valueNoise(x * 2.7, y * 2.7) * 0.4;
}

/**
 * Builds the dirt overlay texture (M8 L6): a 256x256 canvas with splotch
 * clusters and downward streaks — mud splatter from the wheel arches, not a
 * flat darkening. The alpha channel carries the grunge amount; `level` scales
 * the density and the darkness.
 */
function buildDirtTexture(level: number): THREE.CanvasTexture {
  const size = 256;
  const density = 0.35 + 0.65 * level;
  const canvas = document.createElement("canvas");
  canvas.width = size;
  canvas.height = size;
  const ctx = canvas.getContext("2d")!;
  ctx.clearRect(0, 0, size, size);

  // Splotches: browns/greys with varying alpha, denser near the bottom edge
  // (the game accumulates dirt low on the body).
  const spots = Math.round(900 * density);
  for (let i = 0; i < spots; i++) {
    const nx = (i * 0.7301 + 0.31) % 1;
    const ny = (i * 0.9137 + 0.77) % 1;
    const x = nx * size;
    const y = ny * size;
    const n = grungeAt(nx * 6, ny * 6, i);
    // Bias density downward.
    const bias = 0.35 + 0.65 * ny;
    if (n * bias < 0.42) continue;
    const r = 1.5 + n * 7;
    const brown = n * bias;
    ctx.fillStyle = `rgba(${70 + brown * 40}, ${55 + brown * 30}, ${38 + brown * 22}, ${(0.35 + n * 0.5) * (0.4 + 0.6 * level)})`;
    ctx.beginPath();
    ctx.arc(x, y, r, 0, Math.PI * 2);
    ctx.fill();
  }

  // Streaks: vertical runs from the splotch clusters (rain/run-off marks).
  const streaks = Math.round(140 * density);
  for (let i = 0; i < streaks; i++) {
    const nx = (i * 0.5171 + 0.13) % 1;
    const ny = (i * 0.7717 + 0.53) % 1;
    const n = grungeAt(nx * 9, ny * 9, i + 99);
    if (n < 0.55) continue;
    const x = nx * size;
    const y = ny * size;
    const len = 6 + n * 22;
    const grad = ctx.createLinearGradient(x, y, x, y + len);
    grad.addColorStop(0, `rgba(60, 48, 35, ${0.28 * n * level})`);
    grad.addColorStop(1, "rgba(60, 48, 35, 0)");
    ctx.fillStyle = grad;
    ctx.fillRect(x, y, 1.5, len);
  }

  const tex = new THREE.CanvasTexture(canvas);
  tex.wrapS = THREE.RepeatWrapping;
  tex.wrapT = THREE.RepeatWrapping;
  return tex;
}

/**
 * Composites the dirt overlay onto a copy of a material's diffuse map and
 * returns the new texture (the original stays untouched for restore).
 */
function compositeDirt(map: THREE.Texture, dirt: THREE.Texture, level: number): THREE.Texture {
  const src = map.image as HTMLImageElement | HTMLCanvasElement | ImageBitmap | undefined;
  const w = src?.width ?? 256;
  const h = src?.height ?? 256;
  const canvas = document.createElement("canvas");
  canvas.width = w;
  canvas.height = h;
  const ctx = canvas.getContext("2d")!;

  if (src) {
    ctx.drawImage(src as CanvasImageSource, 0, 0);
  } else {
    ctx.fillStyle = "#c8c8c8";
    ctx.fillRect(0, 0, w, h);
  }

  // Draw the dirt overlay, tiled like the source map, in multiply mode. The
  // level darkens the overlay further (the game's dirtLevel scales the
  // dirt map's contribution).
  const dirtCanvas = dirt.image as HTMLCanvasElement;
  ctx.globalCompositeOperation = "multiply";
  ctx.globalAlpha = 1;
  for (let y = 0; y < h; y += dirtCanvas.height) {
    for (let x = 0; x < w; x += dirtCanvas.width) {
      ctx.drawImage(dirtCanvas, x, y);
    }
  }

  // A level-scaled darkening pass: mud dulls the paint.
  if (level > 0) {
    ctx.globalCompositeOperation = "source-atop";
    ctx.fillStyle = `rgba(58, 45, 32, ${0.35 * level})`;
    ctx.fillRect(0, 0, w, h);
  }

  ctx.globalCompositeOperation = "source-over";
  ctx.globalAlpha = 1;

  const tex = new THREE.CanvasTexture(canvas);
  tex.wrapS = map.wrapS;
  tex.wrapT = map.wrapT;
  tex.flipY = map.flipY;
  // Keep the source's colour space: the composite is a diffuse map.
  tex.colorSpace = map.colorSpace;
  tex.needsUpdate = true;
  return tex;
}

function disposeTree(root: THREE.Object3D): void {
  root.traverse((obj) => {
    const mesh = obj as THREE.Mesh;
    if (mesh.isMesh === true) {
      mesh.geometry?.dispose();
      const mats = Array.isArray(mesh.material) ? mesh.material : [mesh.material];
      for (const mat of mats) {
        for (const v of Object.values(mat)) {
          if (v && (v as THREE.Texture).isTexture) (v as THREE.Texture).dispose();
        }
        mat.dispose();
      }
    }
  });
}










