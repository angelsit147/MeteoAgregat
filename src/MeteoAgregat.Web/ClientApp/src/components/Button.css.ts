import { globalStyle } from '@vanilla-extract/css';
import { tokens } from '../styles/tokens';

globalStyle('.button', {
  minHeight: '44px',
  display: 'inline-flex',
  alignItems: 'center',
  justifyContent: 'center',
  gap: tokens.space.controlGap,
  padding: '10px 19px',
  borderRadius: '10px',
  border: '1px solid transparent',
  textDecoration: 'none',
  lineHeight: '1.4',
  fontSize: '.9rem',
  fontWeight: '600',
  transition: 'background .15s',
});

globalStyle('.button.primary', {
  background: 'var(--blue)',
  color: tokens.color.white,
  boxShadow: '0 3px 9px #2558d91c',
});

globalStyle('.button.primary:hover', {
  background: '#1747c0',
});

globalStyle('.button.secondary', {
  color: '#2e4a71',
  background: tokens.color.white,
  borderColor: '#ced9e9',
});

globalStyle('.button.secondary:hover', {
  background: '#edf3ff',
});

globalStyle('.button.danger', {
  background: '#b72e3d',
  color: tokens.color.white,
});

globalStyle('.button.full', {
  width: '100%',
});

globalStyle('.search-panel>.button', {
  minHeight: '56px',
});

globalStyle('.text-button', {
  border: '0',
  background: 'none',
  padding: '4px',
  color: 'var(--blue)',
  fontWeight: '600',
  minHeight: tokens.size.infoTarget,
});

globalStyle('.icon-button', {
  border: '1px solid var(--border)',
  background: tokens.color.white,
  color: '#375b98',
  borderRadius: '11px',
  minWidth: '44px',
  minHeight: '44px',
  fontSize: '1.45rem',
  lineHeight: '1',
});

globalStyle('.icon-button[aria-pressed=true]', {
  color: '#925c00',
  background: '#fff7e5',
  borderColor: '#ead4a8',
});

globalStyle('.icon-button.small', {
  fontSize: '1.3rem',
  flexShrink: '0',
});
