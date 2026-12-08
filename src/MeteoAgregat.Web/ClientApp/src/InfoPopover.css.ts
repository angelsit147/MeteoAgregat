import { globalStyle, globalKeyframes } from '@vanilla-extract/css';
import { tokens } from './styles/tokens';

globalStyle('.search-results[aria-busy=true] .search-option', {
  opacity: '.55',
  cursor: 'wait',
});

globalStyle('.search-widget:has(.search-input[aria-busy=true])::after', {
  content: '""',
  position: 'absolute',
  top: tokens.space.sectionGap,
  width: tokens.type.base,
  height: tokens.type.base,
  border: '2px solid #d5dff0',
  borderTopColor: 'var(--blue)',
  borderRadius: '50%',
  animation: 'search-spin .8s linear infinite',
  pointerEvents: 'none',
});

globalStyle('.search-option[aria-disabled=true]', {
  pointerEvents: 'none',
});

globalStyle('.source-count', {
  display: 'inline-flex',
  alignItems: 'center',
  gap: '5px',
  fontSize: '.75rem',
  color: '#315caa',
  lineHeight: '1.6',
  letterSpacing: 'normal',
});

// Видимий знак довідки має окрему область взаємодії для миші та дотику.
globalStyle('.source-info', {
  position: 'relative',
  isolation: 'isolate',
  width: tokens.size.infoTarget,
  height: tokens.size.infoTarget,
  flexShrink: '0',
  border: '0',
  borderRadius: '50%',
  background: 'transparent',
  color: tokens.color.blue,
  font: '700 12px Georgia,serif',
  padding: '0',
});

globalStyle('.source-info::before', {
  content: '""',
  position: 'absolute',
  zIndex: '-1',
  pointerEvents: 'none',
  left: '50%',
  top: '50%',
  width: tokens.size.compactInfoGlyph,
  height: tokens.size.compactInfoGlyph,
  transform: 'translate(-50%,-50%)',
  border: '1px solid #ccd9ed',
  borderRadius: '50%',
  background: '#f3f7ff',
});

globalStyle('.source-popover', {
  whiteSpace: 'normal',
  position: 'fixed',
  inset: 'auto',
  margin: '0',
  width: 'max-content',
  maxWidth: 'min(280px,calc(100vw - 24px))',
  padding: '14px 18px',
  background: 'white',
  color: tokens.color.text,
  border: '1px solid #ced9e9',
  borderRadius: '12px',
  boxShadow: '0 9px 35px #1c355a26',
  fontSize: '.85rem',
  lineHeight: '1.6',
});

globalStyle('.source-popover ul', {
  margin: '6px 0 0',
  paddingLeft: tokens.size.infoGlyph,
});

globalStyle('.source-popover p', {
  margin: '6px 0 0',
});

globalStyle('.source-popover::backdrop', {
  background: 'transparent',
});

globalStyle('.attribution', {
  fontSize: '.72rem',
  lineHeight: '1.7',
  color: tokens.color.muted,
  padding: '18px 8px 0',
  overflowWrap: 'anywhere',
});

globalStyle('.attribution p', {
  margin: '5px 0',
});

globalStyle('.attribution a', {
  fontWeight: '500',
});

globalStyle('.day-tab', {
  minHeight: '80px',
});

globalStyle('#timeZone', {
  margin: '0 0 10px',
  fontSize: '.72rem',
});

globalStyle('.metric .source-count', {
  fontSize: '.68rem',
});

globalKeyframes('search-spin', {
  to: {
    transform: 'rotate(360deg)',
  },
});

globalStyle('.search-widget:has(.search-input[aria-busy=true])::after', {
  '@media': {
    [tokens.media.reducedMotion]: {
      animation: 'none',
    },
  },
});

globalStyle('.day-tab', {
  '@media': {
    [tokens.media.smallTablet]: {
      minHeight: '74px',
    },
  },
});
