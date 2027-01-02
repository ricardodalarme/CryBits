// @ts-check
import starlight from "@astrojs/starlight";
import { defineConfig } from "astro/config";
import mermaid from "astro-mermaid";
import starlightLinksValidator from "starlight-links-validator";
import starlightLlmsTxt from "starlight-llms-txt";
import { fonts } from "./src/fonts.mjs";
import { repo } from "./src/links.mjs";
import { sidebar } from "./src/sidebar.mjs";

export default defineConfig({
  site: "https://crybits.dalarme.dev",
  // Every internal link is written with the slash.
  trailingSlash: "always",
  fonts,
  integrations: [
    // Before Starlight, so that diagrams are taken out of the code blocks first.
    mermaid({ theme: "neutral", autoTheme: true }),
    starlight({
      title: "CryBits",
      description: "The open source engine for making your own 2D online RPG.",
      logo: {
        light: "./src/assets/logo.svg",
        dark: "./src/assets/logo-on-dark.svg",
        replacesTitle: true,
      },
      favicon: "/favicon.svg",
      editLink: { baseUrl: `${repo}/edit/main/website/` },
      lastUpdated: true,
      head: [
        {
          tag: "meta",
          attrs: { property: "og:image", content: "https://crybits.dalarme.dev/social.png" },
        },
      ],
      sidebar,
      components: {
        Head: "./src/components/Head.astro",
        SocialIcons: "./src/components/SocialIcons.astro",
        ThemeSelect: "./src/components/ThemeSelect.astro",
      },
      customCss: ["./src/styles/docs.css"],
      expressiveCode: {
        themes: ["github-dark"],
        useStarlightUiThemeColors: false,
        defaultProps: { frame: "none", wrap: true },
        styleOverrides: {
          borderRadius: "0",
          borderWidth: "0",
          codeBackground: "var(--cb-code)",
          frames: { frameBoxShadowCssValue: "none" },
        },
      },
      plugins: [starlightLinksValidator(), starlightLlmsTxt()],
    }),
  ],
});
