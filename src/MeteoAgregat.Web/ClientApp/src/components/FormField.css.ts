import { globalStyle } from '@vanilla-extract/css';
import { tokens } from '../styles/tokens';

globalStyle('.auth-shell', {
  maxWidth: '530px',
  margin: '0 auto',
  padding: '60px 22px 65px',
  minHeight: 'calc(100vh - 162px)',
});

globalStyle('.auth-card', {
  padding: '36px 38px',
});

globalStyle('.auth-card h1', {
  fontSize: '1.85rem',
  fontWeight: '650',
});

globalStyle('.auth-card>.muted', {
  fontSize: '.91rem',
  marginBottom: tokens.space.pageInset,
});

globalStyle('.auth-card .eyebrow', {
  marginBottom: tokens.type.base,
});

globalStyle('.field', {
  display: 'flex',
  flexDirection: 'column',
  gap: '7px',
  marginBottom: tokens.space.sectionGap,
  minWidth: '0',
});

globalStyle('.field>label,.field>.field-label', {
  fontWeight: '600',
  fontSize: '.86rem',
});

globalStyle('.field input:not([type=checkbox]),.field select', {
  display: 'block',
  width: '100%',
  height: '48px',
  padding: '10px 13px',
  border: '1px solid #cbd7e7',
  borderRadius: tokens.space.controlGap,
  color: '#203751',
  background: tokens.color.white,
  minWidth: '0',
});

globalStyle('.field input[readonly]', {
  background: tokens.color.background,
  color: tokens.color.muted,
});

globalStyle('.field input[aria-invalid=true]', {
  borderColor: '#b72e3d',
});

// Позиціювання парольного поля залишає окрему область для перемикача видимості.
globalStyle('.password-field', {
  position: 'relative',
});

globalStyle('.password-field input', {
  paddingRight: '85px!important',
});

globalStyle('.password-toggle', {
  position: 'absolute',
  right: '4px',
  top: '3px',
  bottom: '3px',
  minWidth: '72px',
  background: 'none',
  border: '0',
  color: '#426398',
  fontSize: '.75rem',
  padding: '6px 9px',
  borderRadius: '6px',
});

globalStyle('.field-error', {
  fontSize: '.77rem',
  color: '#a52b3c',
  lineHeight: '1.5',
});

globalStyle('.field-error:empty', {
  display: 'none',
});

globalStyle('.field-help', {
  color: tokens.color.muted,
  fontSize: '.76rem',
  lineHeight: '1.6',
  margin: '0 0 17px',
});

globalStyle('.field .field-help', {
  margin: '0',
});

globalStyle('.checkbox-field label', {
  display: 'block',
  lineHeight: '1.7',
  fontSize: tokens.type.small,
  fontWeight: '400',
});

globalStyle('.checkbox-field input', {
  accentColor: tokens.color.blue,
  width: tokens.size.infoGlyph,
  height: tokens.size.infoGlyph,
  verticalAlign: 'middle',
  margin: '0 6px 2px 0',
});

globalStyle('.auth-links', {
  marginTop: '25px',
  display: 'flex',
  flexDirection: 'column',
  alignItems: 'center',
  gap: '15px',
  fontSize: '.83rem',
  color: '#5c708c',
});

globalStyle('.auth-footnote', {
  textAlign: 'center',
  margin: '24px 0 0',
  fontSize: '.78rem',
  color: tokens.color.muted,
});

globalStyle('.profile-shell', {
  maxWidth: '1100px',
});

globalStyle('.profile-grid', {
  display: 'grid',
  gridTemplateColumns: 'minmax(0,1fr) 310px',
  gap: '24px',
  alignItems: 'start',
});

globalStyle('.profile-main', {
  display: 'flex',
  flexDirection: 'column',
  gap: '22px',
});

globalStyle('.form-card', {
  padding: tokens.space.pageInset,
});

globalStyle('.form-card h2', {
  fontSize: '1.2rem',
  marginBottom: '13px',
});

globalStyle('.profile-favorites .favorite-row', {
  borderBottom: '1px solid #edf1f7',
});

globalStyle('.profile-favorites>.button', {
  marginTop: '22px',
});

globalStyle('.form-actions', {
  display: 'flex',
  gap: '12px',
  alignItems: 'center',
  flexWrap: 'wrap',
});

globalStyle('.default-city', {
  background: '#f2f6fc',
  border: '1px solid #e1e9f4',
  borderRadius: tokens.space.controlGap,
  padding: '12px 14px',
  fontSize: '.9rem',
  overflowWrap: 'anywhere',
  margin: '0',
});

globalStyle('.danger-zone', {
  borderColor: '#e9cdd3',
  background: '#fffafb',
});

globalStyle('.danger-zone h2', {
  color: '#a42b3d',
});

globalStyle('.terms-shell', {
  maxWidth: '860px',
});

globalStyle('.terms-shell .form-card', {
  padding: '38px 45px',
});

globalStyle('.terms-shell h1', {
  fontSize: '2.15rem',
});

globalStyle('.terms-shell h2', {
  marginTop: '30px',
  fontSize: '1.2rem',
});

globalStyle('.terms-shell p,.terms-shell li', {
  fontSize: '.94rem',
  color: '#485e79',
  lineHeight: '1.85',
});

globalStyle('dialog', {
  border: '1px solid #dce4ef',
  borderRadius: tokens.size.infoGlyph,
  background: 'white',
  color: tokens.color.text,
  maxWidth: '530px',
  width: 'calc(100% - 32px)',
  padding: '30px',
  boxShadow: '0 30px 100px #10284535',
});

globalStyle('dialog::backdrop', {
  background: '#122b4c70',
  backdropFilter: 'blur(3px)',
});

globalStyle('dialog h2', {
  fontSize: '1.35rem',
});

globalStyle('dialog>.muted,dialog form>.muted', {
  fontSize: '.87rem',
});

globalStyle('dialog .form-actions', {
  justifyContent: 'end',
});

globalStyle('.profile-shell #reloadProfile', {
  marginBottom: tokens.space.sectionGap,
});

globalStyle('.auth-card #formMessage', {
  fontSize: tokens.type.small,
});

globalStyle('.auth-card .notice a.button', {
  marginTop: '14px',
});
