/**
 * The mark: three lapilli, the small stones a volcano throws out. A large basalt one, an ember one still glowing, and a
 * grey one of ash. public/favicon.svg draws the same shapes.
 */
export function Logo({ size = 28 }: { size?: number }) {
  return (
    <svg
      className="logo"
      width={size}
      height={size}
      viewBox="0 0 32 32"
      aria-hidden="true"
      focusable="false"
    >
      <path
        fill="var(--basalt)"
        d="M4.6 17 L7.2 12.4 C9.4 10.3 12.4 9.4 15.6 9.6 C20.6 10 24.2 13 23.8 17.9 C23.4 22.8 19 26.2 13.2 26 C7.8 25.8 4.4 22.8 4.4 19 Z"
      />
      <path
        fill="var(--ember)"
        d="M21.6 9.4 C21.4 6.6 23.4 4.4 26.2 4.2 L29.4 5.4 C30.8 6.8 31.2 8.6 30.4 10.4 C29.4 12.4 27 13.2 24.6 12.6 C22.8 12.1 21.7 11 21.6 9.4 Z"
      />
      <path
        fill="#7b8580"
        d="M24.6 21.4 C24.6 19.8 25.8 18.6 27.4 18.6 C29 18.6 30.2 19.8 29.9 21.6 L29.2 23.4 C28.4 24.4 27 24.6 25.8 24 C25 23.5 24.6 22.6 24.6 21.4 Z"
      />
    </svg>
  );
}
