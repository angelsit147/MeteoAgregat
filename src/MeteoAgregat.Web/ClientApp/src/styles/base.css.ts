import { globalStyle } from '@vanilla-extract/css';
import { tokens } from './tokens';

globalStyle(':root', {
  fontFamily: 'Inter,"Segoe UI",system-ui,-apple-system,sans-serif',
  color: tokens.color.text,
  background: tokens.color.background,
  fontSize: tokens.type.base,
  lineHeight: '1.6',
  fontSynthesis: 'none',
  vars: {
    '--blue': tokens.color.blue,
    '--muted': tokens.color.muted,
    '--border': tokens.color.border,
    '--shadow': tokens.shadow.card,
  },
});

globalStyle('*', {
  boxSizing: 'border-box',
});

globalStyle('body', {
  margin: '0',
});

globalStyle('button,input,select,textarea', {
  font: 'inherit',
});

globalStyle('button,a,input,select,summary', {
  touchAction: 'manipulation',
});

globalStyle('button,a,summary', {
  WebkitTapHighlightColor: 'transparent',
});

globalStyle('a', {
  color: 'var(--blue)',
  textUnderlineOffset: '4px',
});

globalStyle('button', {
  cursor: 'pointer',
});

globalStyle('button:disabled', {
  cursor: 'wait',
  opacity: '.6',
});

globalStyle(
  'button:focus-visible,a:focus-visible,input:focus-visible,summary:focus-visible,select:focus-visible',
  {
    outline: '3px solid #376ade',
    outlineOffset: '4px',
  },
);

globalStyle('h1,h2,h3,p', {
  marginTop: '0',
});

globalStyle('h1,h2,h3', {
  lineHeight: '1.25',
  letterSpacing: '-.025em',
});

globalStyle('h1', {
  fontSize: 'clamp(1.85rem,3vw,2.7rem)',
  fontWeight: '650',
  marginBottom: '12px',
});

globalStyle('h2', {
  fontSize: '1.4rem',
  marginBottom: '8px',
});

globalStyle('h3', {
  fontSize: '1.05rem',
});

globalStyle('p', {
  marginBottom: tokens.type.base,
});

globalStyle('[hidden]', {
  display: 'none!important',
});

globalStyle('.muted', {
  color: 'var(--muted)',
});

globalStyle('.small', {
  fontSize: tokens.type.small,
});

globalStyle('.sr-only', {
  position: 'absolute',
  width: '1px',
  height: '1px',
  padding: '0',
  margin: '-1px',
  overflow: 'hidden',
  clip: 'rect(0,0,0,0)',
  whiteSpace: 'nowrap',
  border: '0',
});
