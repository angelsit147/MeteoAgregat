import { globalStyle, globalKeyframes } from '@vanilla-extract/css';
import { tokens } from '../styles/tokens';

globalStyle('.notice', {
  padding: '14px 18px',
  border: '1px solid #d4e2f5',
  background: '#edf4ff',
  color: '#285185',
  borderRadius: '11px',
  fontSize: '.88rem',
  marginBottom: tokens.space.sectionGap,
  overflowWrap: 'anywhere',
});

globalStyle('.notice.warning,.notice.warn', {
  background: '#fff8e9',
  color: '#805100',
  borderColor: '#ead9b2',
});

globalStyle('.notice.error', {
  background: '#fff1f2',
  color: '#9c293a',
  borderColor: '#edcbd0',
});

globalStyle('.notice.success', {
  background: '#edf7f2',
  color: tokens.color.success,
  borderColor: '#c1dfd1',
});

globalStyle('.loader', {
  width: '42px',
  height: '42px',
  border: '3px solid #dce7fb',
  borderTopColor: 'var(--blue)',
  borderRadius: '50%',
  animation: 'spin 1s linear infinite',
  marginBottom: '25px',
});

globalStyle('.state-symbol', {
  fontSize: '3rem',
  color: '#9bb7de',
  marginBottom: tokens.type.base,
});

globalKeyframes('spin', {
  to: {
    transform: 'rotate(360deg)',
  },
});
