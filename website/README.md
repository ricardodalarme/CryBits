# The CryBits website

The landing page and the documentation, built with [Astro](https://astro.build) and
[Starlight](https://starlight.astro.build). You need [Bun](https://bun.sh).

```bash
bun install
bun run dev      # http://localhost:4321
bun run check    # Biome and type checks
bun run build    # into dist/, and fails on a broken internal link
```

| To change            | Edit                                          |
| -------------------- | --------------------------------------------- |
| A documentation page | `src/content/docs/`                           |
| The sidebar          | `src/sidebar.mjs`                             |
| The landing page     | `src/pages/index.astro` and `src/components/` |
| Colours              | `src/styles/`                                 |
| Fonts                | `src/fonts.mjs`                               |

Decision records are not part of the site; they stay in [`docs/decisions`](../docs/decisions/README.md).

The clips and editor pictures come from the sample game. `public/media/fight.mp4` is the real
client and `public/media/maps.mp4` is the real editor; record them again when either changes a lot.
