// Stylised shuttlecock used as the brand mark in headers / footers.
// Direct port of the inline SVG in app.jsx.
export function ShuttleIcon({ size = 22, className = '' }: { size?: number; className?: string }) {
  return (
    <svg viewBox="0 0 32 32" width={size} height={size} className={className} aria-hidden="true">
      <g fill="currentColor">
        <circle cx="24" cy="8" r="3" />
        <path
          d="M22 10 L8 24 L11 27 L14 25 L13 22 L17 21 L16 18 L20 17 L19 14 L23 13 L22 10 Z"
          stroke="currentColor"
          strokeWidth="0.6"
          strokeLinejoin="round"
        />
        <circle cx="9.5" cy="25.5" r="1.6" opacity="0.5" />
      </g>
    </svg>
  );
}
