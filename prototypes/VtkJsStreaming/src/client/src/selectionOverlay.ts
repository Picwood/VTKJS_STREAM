export const maximumExactNodeOverlayPoints = 1_000_000;
export const maximumSampledNodeOverlayPoints = 500_000;

export function getNodeOverlayStride(selectedPointCount: number): number {
  if (!Number.isSafeInteger(selectedPointCount) || selectedPointCount < 0)
    throw new Error('The selected point count is invalid.');
  if (selectedPointCount <= maximumExactNodeOverlayPoints) return 1;
  return Math.ceil(selectedPointCount / maximumSampledNodeOverlayPoints);
}

export interface FilledFaceOverlayGeometry {
  readonly positions: Float32Array;
  readonly polys: Uint32Array;
  readonly borderLines: Uint32Array;
  readonly triangleCount: number;
}

export interface FilledFaceOverlayOptions {
  readonly sourceElementIds?: Int32Array | null;
  readonly keepElementEdges?: boolean;
  readonly creaseAngleDegrees?: number;
}

/**
 * Builds compact filled-triangle polygons plus clean perimeter / crease / element-boundary lines
 * for a set of selected mesh triangles, omitting coplanar interior tessellation diagonals.
 */
export function buildFilledFaceOverlay(
  connectivity: Uint32Array,
  positions: Float32Array,
  triangleIndices: readonly number[],
  options: FilledFaceOverlayOptions = {},
): FilledFaceOverlayGeometry {
  const pointCount = Math.floor(positions.length / 3);
  const keepElementEdges = options.keepElementEdges === true;
  const sourceElementIds = options.sourceElementIds ?? null;
  const creaseCosine = Math.cos((options.creaseAngleDegrees ?? 30) * Math.PI / 180);

  const vertexMap = new Map<number, number>();
  const compactPositions: number[] = [];
  const polys = new Uint32Array(triangleIndices.length * 4);
  const localTris = new Uint32Array(triangleIndices.length * 3);
  const normals = new Float32Array(triangleIndices.length * 3);

  const mapVertex = (sourcePoint: number): number => {
    const existing = vertexMap.get(sourcePoint);
    if (existing !== undefined) return existing;
    const next = vertexMap.size;
    vertexMap.set(sourcePoint, next);
    const offset = sourcePoint * 3;
    compactPositions.push(positions[offset] ?? 0, positions[offset + 1] ?? 0, positions[offset + 2] ?? 0);
    return next;
  };

  let validTriangles = 0;
  const validSourceTriangles: number[] = [];
  for (let i = 0; i < triangleIndices.length; i += 1) {
    const tri = triangleIndices[i]!;
    const base = tri * 3;
    if (base < 0 || base + 2 >= connectivity.length) continue;
    const p0 = connectivity[base]!;
    const p1 = connectivity[base + 1]!;
    const p2 = connectivity[base + 2]!;
    if (p0 >= pointCount || p1 >= pointCount || p2 >= pointCount) continue;

    const a = mapVertex(p0);
    const b = mapVertex(p1);
    const c = mapVertex(p2);

    const polyOffset = validTriangles * 4;
    polys[polyOffset] = 3;
    polys[polyOffset + 1] = a;
    polys[polyOffset + 2] = b;
    polys[polyOffset + 3] = c;

    const triOffset = validTriangles * 3;
    localTris[triOffset] = a;
    localTris[triOffset + 1] = b;
    localTris[triOffset + 2] = c;

    const ax = compactPositions[a * 3]!, ay = compactPositions[a * 3 + 1]!, az = compactPositions[a * 3 + 2]!;
    const ux = compactPositions[b * 3]! - ax, uy = compactPositions[b * 3 + 1]! - ay, uz = compactPositions[b * 3 + 2]! - az;
    const vx = compactPositions[c * 3]! - ax, vy = compactPositions[c * 3 + 1]! - ay, vz = compactPositions[c * 3 + 2]! - az;
    const nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
    const len = Math.hypot(nx, ny, nz);
    if (len > 0) {
      normals[triOffset] = nx / len;
      normals[triOffset + 1] = ny / len;
      normals[triOffset + 2] = nz / len;
    }

    validSourceTriangles.push(tri);
    validTriangles += 1;
  }

  const uniqueCount = Math.max(1, vertexMap.size);
  const kept = -1;
  const dropped = -2;
  const edges = new Map<number, number>();

  for (let t = 0; t < validTriangles; t += 1) {
    const base = t * 3;
    for (let side = 0; side < 3; side += 1) {
      const u = localTris[base + side]!;
      const v = localTris[base + (side + 1) % 3]!;
      if (u === v) continue;
      const key = (u < v ? u : v) * uniqueCount + (u < v ? v : u);
      const other = edges.get(key);
      if (other === undefined) {
        edges.set(key, t);
        continue;
      }
      if (other < 0) {
        if (other === dropped) edges.set(key, kept);
        continue;
      }
      const sameElement = !keepElementEdges
        || !sourceElementIds
        || sourceElementIds[validSourceTriangles[other]!] === sourceElementIds[validSourceTriangles[t]!];
      let smoothInterior = sameElement;
      if (smoothInterior) {
        const o3 = other * 3;
        const t3 = t * 3;
        const dotProduct = normals[o3]! * normals[t3]! + normals[o3 + 1]! * normals[t3 + 1]! + normals[o3 + 2]! * normals[t3 + 2]!;
        smoothInterior = dotProduct >= creaseCosine;
      }
      edges.set(key, smoothInterior ? dropped : kept);
    }
  }

  let keptEdgeCount = 0;
  for (const state of edges.values()) if (state !== dropped) keptEdgeCount += 1;
  const borderLines = new Uint32Array(keptEdgeCount * 3);
  let lineOffset = 0;
  for (const [key, state] of edges) {
    if (state === dropped) continue;
    const first = Math.floor(key / uniqueCount);
    const second = key - first * uniqueCount;
    borderLines[lineOffset] = 2;
    borderLines[lineOffset + 1] = first;
    borderLines[lineOffset + 2] = second;
    lineOffset += 3;
  }

  return {
    positions: new Float32Array(compactPositions),
    polys: validTriangles === triangleIndices.length ? polys : polys.subarray(0, validTriangles * 4),
    borderLines,
    triangleCount: validTriangles,
  };
}
