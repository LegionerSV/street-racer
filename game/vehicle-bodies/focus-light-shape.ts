function roundedEdge(
  t: number,
  along: number,
  across: number,
): [number, number] {
  const corner = 0.18;
  if (t < corner) {
    const angle = Math.PI * (1.25 + (0.25 * t) / corner);
    return [along + along * Math.cos(angle), across + across * Math.sin(angle)];
  }
  if (t > 1 - corner) {
    const angle = Math.PI * (1.5 + (0.25 * (t - 1 + corner)) / corner);
    return [
      1 - along + along * Math.cos(angle),
      across + across * Math.sin(angle),
    ];
  }
  return [along + ((1 - 2 * along) * (t - corner)) / (1 - 2 * corner), 0];
}

export function focusLightCoordinates(u: number, v: number): [number, number] {
  const bottom = roundedEdge(u, 0.17, 0.27);
  const leftEdge = roundedEdge(v, 0.27, 0.17);
  const left = [leftEdge[1], leftEdge[0]],
    right = [1 - left[0], left[1]];
  const top = [bottom[0], 1 - bottom[1]];
  const corner = roundedEdge(0, 0.17, 0.27);
  const bilinear = [
    corner[0] + (1 - 2 * corner[0]) * u,
    corner[1] + (1 - 2 * corner[1]) * v,
  ];
  return [0, 1].map(
    (i) =>
      (1 - v) * bottom[i] +
      v * top[i] +
      (1 - u) * left[i] +
      u * right[i] -
      bilinear[i],
  ) as [number, number];
}
