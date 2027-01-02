// The three families of the site. Astro serves them from the site itself and gives each one a
// fallback with the same metrics, so text does not move when the file arrives.
import { fontProviders } from "astro/config";

/** Each family has its own range of variable weights. */
const family = (
  /** @type {string} */ name,
  /** @type {`--${string}`} */ cssVariable,
  /** @type {string} */ weights,
  /** @type {string} */ generic,
) => ({
  provider: fontProviders.fontsource(),
  name,
  cssVariable,
  weights: /** @type {[string]} */ ([weights]),
  styles: /** @type {["normal"]} */ (["normal"]),
  subsets: /** @type {[string, string]} */ (["latin", "latin-ext"]),
  fallbacks: [generic],
});

export const fonts = [
  family("Inter", "--font-body", "100 900", "sans-serif"),
  family("Rubik", "--font-head", "300 900", "sans-serif"),
  family("JetBrains Mono", "--font-code", "100 800", "monospace"),
];
