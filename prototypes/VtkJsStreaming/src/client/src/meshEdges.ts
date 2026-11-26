/**
 * Element edges of a rendered surface, as VTK line cells over the chunk's own points.
 *
 * The renderer sends triangles: a quadrilateral face arrives as two, a second-order face as four or six.
 * An edge shared by two triangles of the same element whose normals nearly agree is such a tessellation
 * line and is left out. Every other edge is an element edge: between two elements, between two faces of
 * one element, or on an open boundary. The angle test is a heuristic for "same face"; a second-order face
 * curved by more than the limit would show its tessellation lines.
 */
export function elementEdgeLines(connectivity: Uint32Array, positions: Float32Array, sourceElementIds: Int32Array,
  sameFaceAngleDegrees = 30): Uint32Array {
  const triangles = Math.min(Math.floor(connectivity.length / 3), sourceElementIds.length);
  const points = Math.floor(positions.length / 3);
  const cosine = Math.cos(sameFaceAngleDegrees * Math.PI / 180);
  const kept = -1, dropped = -2;
  // Edge key -> first triangle seen, or its final state once a second triangle decided it.
  const edges = new Map<number, number>();
  const normal = (triangle: number): [number, number, number] => {
    const a = connectivity[triangle * 3]! * 3, b = connectivity[triangle * 3 + 1]! * 3, c = connectivity[triangle * 3 + 2]! * 3;
    const ux = positions[b]! - positions[a]!, uy = positions[b + 1]! - positions[a + 1]!, uz = positions[b + 2]! - positions[a + 2]!;
    const vx = positions[c]! - positions[a]!, vy = positions[c + 1]! - positions[a + 1]!, vz = positions[c + 2]! - positions[a + 2]!;
    const x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx;
    const length = Math.hypot(x, y, z);
    return length > 0 ? [x / length, y / length, z / length] : [0, 0, 0];
  };
  for (let triangle = 0; triangle < triangles; triangle += 1) {
    for (let side = 0; side < 3; side += 1) {
      const first = connectivity[triangle * 3 + side]!, second = connectivity[triangle * 3 + (side + 1) % 3]!;
      if (first === second || first >= points || second >= points) continue;
      const key = Math.min(first, second) * points + Math.max(first, second);
      const other = edges.get(key);
      if (other === undefined) { edges.set(key, triangle); continue; }
      if (other < 0) { if (other === dropped) edges.set(key, kept); continue; } // A third triangle: not a simple tessellation line.
      let internal = sourceElementIds[other] === sourceElementIds[triangle];
      if (internal) {
        const left = normal(other), right = normal(triangle);
        internal = left[0] * right[0] + left[1] * right[1] + left[2] * right[2] >= cosine;
      }
      edges.set(key, internal ? dropped : kept);
    }
  }
  let count = 0;
  for (const state of edges.values()) if (state !== dropped) count += 1;
  const lines = new Uint32Array(count * 3);
  let offset = 0;
  for (const [key, state] of edges) {
    if (state === dropped) continue;
    const first = Math.floor(key / points);
    lines[offset] = 2; lines[offset + 1] = first; lines[offset + 2] = key - first * points;
    offset += 3;
  }
  return lines;
}
