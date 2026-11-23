import { globalStyle } from '@vanilla-extract/css';
import { tokens } from '../styles/tokens';

globalStyle('.skip-link', {
  position: 'absolute',
  top: '8px',
  left: '8px',
  transform: 'translateY(-150%)',
  zIndex: '100',
  background: 'white',
  padding: '12px',
});

globalStyle('.skip-link:focus', {
  transform: 'none',
});

globalStyle('.site-header', {
  height: '88px',
  background: tokens.color.white,
  borderBottom: '1px solid var(--border)',
  padding: '0 max(28px,calc((100% - 1240px)/2))',
  display: 'flex',
  alignItems: 'center',
  justifyContent: 'space-between',
  gap: tokens.space.sectionGap,
});

globalStyle('.brand', {
  display: 'inline-flex',
  gap: '11px',
  alignItems: 'center',
  textDecoration: 'none',
  color: tokens.color.text,
  fontSize: '1.23rem',
  fontWeight: '750',
  letterSpacing: '-.05em',
});

globalStyle('.brand-accent', {
  color: 'var(--blue)',
});

globalStyle('nav', {
  display: 'flex',
  gap: '30px',
  alignItems: 'center',
});

globalStyle('nav a', {
  textDecoration: 'none',
  fontSize: '.91rem',
  fontWeight: '600',
  color: '#53637a',
  padding: '10px 0',
});

globalStyle('nav a[aria-current]', {
  color: 'var(--blue)',
});

globalStyle('.page-shell', {
  maxWidth: '1296px',
  margin: 'auto',
  padding: '40px 28px 56px',
});

globalStyle('.page-intro', {
  display: 'flex',
  alignItems: 'end',
  justifyContent: 'space-between',
  gap: '24px',
  marginBottom: tokens.space.pageInset,
});

globalStyle('.page-intro p:last-child', {
  marginBottom: '0',
});

globalStyle('.eyebrow', {
  fontSize: '.67rem',
  letterSpacing: '.14em',
  fontWeight: '750',
  color: tokens.color.muted,
  marginBottom: '12px',
});

globalStyle('.edition', {
  fontSize: '.78rem',
  color: 'var(--muted)',
  whiteSpace: 'nowrap',
  paddingBottom: '4px',
});

globalStyle('.site-footer', {
  display: 'flex',
  justifyContent: 'space-between',
  gap: tokens.space.sectionGap,
  flexWrap: 'wrap',
  padding: '25px max(28px,calc((100% - 1240px)/2))',
  borderTop: '1px solid var(--border)',
  fontSize: '.7rem',
  color: tokens.color.muted,
  background: tokens.color.background,
});

globalStyle('.site-footer a', {
  color: '#52677f',
});
