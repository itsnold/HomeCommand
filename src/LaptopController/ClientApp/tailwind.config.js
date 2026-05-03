/** @type {import('tailwindcss').Config} */
export default {
  content: ["./index.html", "./src/**/*.{ts,tsx}"],
  theme: {
    extend: {
      colors: {
        ink: {
          950: "#111827",
          900: "#172033",
          850: "#1f293d",
          800: "#2b364a",
          700: "#3d4a61"
        },
        line: "#334155",
        signal: "#22c55e",
        warn: "#f59e0b",
        fail: "#ef4444"
      },
      boxShadow: {
        glow: "0 1px 2px rgba(15, 23, 42, 0.28)"
      },
      fontFamily: {
        mono: ["JetBrains Mono", "Cascadia Code", "Consolas", "monospace"],
        sans: ["Inter", "Segoe UI", "system-ui", "sans-serif"]
      }
    }
  },
  plugins: []
};
