import { globalStyle } from '@vanilla-extract/css';
import { tokens } from './styles/tokens';

globalStyle('.search-panel', {
  display: 'flex',
  alignItems: 'start',
  gap: '12px',
  marginBottom: tokens.space.pageInset,
});

globalStyle('.search-widget', {
  position: 'relative',
  flex: '1',
  minWidth: '0',
});

globalStyle('.search-input', {
  width: '100%',
  height: '56px',
  border: '1px solid #ced9e9',
  borderRadius: '12px',
  background: tokens.color.white,
  padding: '0 20px',
  color: tokens.color.text,
  boxShadow: '0 3px 12px #213b6305',
});

globalStyle('.search-input::placeholder', {
  color: tokens.color.muted,
});

globalStyle('.search-status', {
  fontSize: '.77rem',
  color: 'var(--muted)',
  margin: '6px 4px 0',
  minHeight: '0',
});

globalStyle('.search-status:empty', {
  display: 'none',
});

globalStyle('.search-results', {
  position: 'absolute',
  zIndex: '30',
  top: '54px',
  left: '0',
  right: '0',
  listStyle: 'none',
  padding: '7px',
  margin: '6px 0',
  background: 'white',
  border: '1px solid var(--border)',
  borderRadius: '12px',
  boxShadow: '0 15px 40px #132d5d26',
  maxHeight: '350px',
  overflow: 'auto',
});

globalStyle('.search-option', {
  display: 'flex',
  flexDirection: 'column',
  padding: '10px 12px',
  borderRadius: '7px',
  cursor: 'pointer',
});

globalStyle('.search-option:hover,.search-option[aria-selected=true]', {
  background: '#edf3ff',
});
