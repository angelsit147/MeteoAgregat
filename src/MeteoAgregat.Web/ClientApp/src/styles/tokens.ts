export const tokens = {
  color: {
    text: '#15253b',
    background: '#f4f7fb',
    white: '#fff',
    blue: '#2558d9',
    muted: '#586a82',
    border: '#e2e9f2',
    success: '#236347',
  },
  space: {
    controlGap: '9px',
    sectionGap: '20px',
    pageInset: '28px',
  },
  // Розмір знака підказки відокремлено від області натискання мишею або дотиком.
  size: {
    infoGlyph: '18px',
    compactInfoGlyph: '16px',
    infoTarget: '32px',
    touchTarget: '40px',
  },
  type: {
    small: '.82rem',
    base: '16px',
  },
  shadow: {
    card: '0 7px 30px #213b6310',
  },
  media: {
    wide: '(min-width:1600px)',
    desktop: '(min-width:1001px)',
    compact: '(max-width:1000px)',
    tablet: '(max-width:800px)',
    smallTablet: '(max-width:600px)',
    mobile: '(max-width:480px)',
    reducedMotion: '(prefers-reduced-motion:reduce)',
    touch: '(pointer:coarse)',
  },
} as const;
