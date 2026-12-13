import { useViewportStore } from "@xyflow/react";

const TILE = 760;

// A fixed pseudo-random scatter of grit, so the ground visibly moves when the camera does.
const GRIT = (() => {
  let seed = 7;
  const random = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
  return Array.from({ length: 190 }, () => {
    const r = 0.7 + random() ** 4 * 4.2;
    return {
      cx: 6 + random() * (TILE - 12),
      cy: 6 + random() * (TILE - 12),
      rx: r * (1 + random() * 0.6),
      ry: r,
      turn: random() * 180,
      shade: random(),
    };
  });
})();

function Scatter({ x = 0, y = 0, zoom = 1 }) {
  return (
    <svg className="ground" aria-hidden="true">
      <pattern
        id="grit"
        width={TILE}
        height={TILE}
        patternUnits="userSpaceOnUse"
        patternTransform={`translate(${x} ${y}) scale(${zoom})`}
      >
        {GRIT.map((g, i) => (
          <ellipse
            key={i}
            cx={g.cx}
            cy={g.cy}
            rx={g.rx}
            ry={g.ry}
            transform={`rotate(${g.turn} ${g.cx} ${g.cy})`}
            className={
              g.shade < 0.55 ? "dark" : g.shade < 0.9 ? "light" : "green"
            }
          />
        ))}
      </pattern>
      <rect width="100%" height="100%" fill="url(#grit)" />
    </svg>
  );
}

export const StillGround = () => <Scatter />;

export function Ground() {
  const x = useViewportStore((s) => s.transform[0]);
  const y = useViewportStore((s) => s.transform[1]);
  const zoom = useViewportStore((s) => s.transform[2]);
  return <Scatter x={x} y={y} zoom={zoom} />;
}
