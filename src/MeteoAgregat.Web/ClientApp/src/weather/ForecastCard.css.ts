import { globalStyle } from '@vanilla-extract/css';
import { tokens } from '../styles/tokens';

// Базове компонування прогнозу й бічних списків задається до адаптивних уточнень.
globalStyle('.weather-layout', {
  display: 'grid',
  gridTemplateColumns: 'minmax(0,1fr) 290px',
  gridTemplateAreas: '"forecast sidebar" "credits sidebar"',
  gridTemplateRows: 'min-content 1fr',
  gap: tokens.space.pageInset,
  alignItems: 'start',
});

globalStyle('.forecast-column', {
  gridArea: 'forecast',
  minWidth: '0',
});

globalStyle('.weather-layout > .attribution', {
  gridArea: 'credits',
  alignSelf: 'start',
  minWidth: '0',
});

globalStyle('.card', {
  border: '1px solid var(--border)',
  borderRadius: tokens.size.infoGlyph,
  background: tokens.color.white,
  boxShadow: 'var(--shadow)',
});

globalStyle('.empty-card', {
  minHeight: '470px',
  textAlign: 'center',
  padding: '65px 30px',
  display: 'flex',
  alignItems: 'center',
  flexDirection: 'column',
  justifyContent: 'center',
  background: 'radial-gradient(ellipse at 50% 0%,#ecf4ff 0,white 67%)',
});

globalStyle('.empty-card h2', {
  fontSize: '1.8rem',
  fontWeight: '600',
});

globalStyle('.empty-card p', {
  maxWidth: '540px',
});

globalStyle('.empty-art', {
  width: '130px',
  height: '130px',
  marginBottom: tokens.size.infoGlyph,
});

globalStyle('.empty-art svg', {
  width: '100%',
  height: '100%',
});

globalStyle('.day-tabs', {
  display: 'grid',
  gridTemplateColumns: 'repeat(5,minmax(0,1fr))',
  gap: tokens.space.controlGap,
  marginBottom: tokens.type.base,
});

globalStyle('.day-tab', {
  background: '#e9eff8',
  border: '1px solid transparent',
  borderRadius: '12px',
  color: '#53657e',
  display: 'flex',
  flexDirection: 'column',
  alignItems: 'center',
  justifyContent: 'center',
  gap: '3px',
  padding: '13px 5px',
  fontSize: '.79rem',
  minHeight: '96px',
});

globalStyle('.day-tab strong', {
  fontSize: '.9rem',
  color: '#243a58',
});

globalStyle('.day-tab[aria-selected=true]', {
  background: 'var(--blue)',
  color: '#edf3ff',
  boxShadow: '0 5px 13px #2558d928',
});

globalStyle('.day-tab[aria-selected=true] strong', {
  color: 'white',
});

globalStyle('.weather-card', {
  padding: '28px 30px 0',
  overflow: 'hidden',
});

globalStyle('.location-heading', {
  display: 'flex',
  alignItems: 'start',
  justifyContent: 'space-between',
  gap: '15px',
});

globalStyle('.location-heading h2', {
  fontSize: '1.8rem',
  overflowWrap: 'anywhere',
});

globalStyle('.location-heading .eyebrow', {
  marginBottom: tokens.space.controlGap,
});

globalStyle('.location-heading p:last-child', {
  marginBottom: '0',
});

globalStyle('.weather-hero', {
  display: 'flex',
  justifyContent: 'space-between',
  alignItems: 'center',
  padding: '25px 0 22px',
  gap: '12px',
});

globalStyle('.temperature', {
  display: 'flex',
  alignItems: 'center',
  gap: '24px',
  fontSize: 'clamp(4rem,6vw,6rem)',
  fontWeight: '550',
  lineHeight: '1.1',
  letterSpacing: '-.07em',
});

globalStyle('.unit-switch', {
  display: 'flex',
  alignItems: 'center',
  fontSize: '.9rem',
  background: '#f1f5fb',
  borderRadius: tokens.space.controlGap,
  padding: '3px',
  gap: '3px',
  letterSpacing: '0',
});

globalStyle('.unit-switch button', {
  border: '0',
  background: 'none',
  color: '#5d6e86',
  borderRadius: '7px',
  minWidth: '39px',
  minHeight: '39px',
  fontWeight: '600',
});

globalStyle('.unit-switch button[aria-pressed=true]', {
  background: tokens.color.white,
  color: 'var(--blue)',
  boxShadow: '0 2px 5px #213b6312',
});

globalStyle('.weather-hero h3', {
  fontSize: '1.3rem',
  margin: '14px 0 6px',
  fontWeight: '600',
});

globalStyle('.weather-hero p', {
  marginBottom: '6px',
});

globalStyle('.forecast-time', {
  fontSize: '.8rem',
  color: '#526985',
});

globalStyle('.weather-icon', {
  width: '154px',
  height: '154px',
  filter: 'drop-shadow(0 10px 10px #9bb1cf13)',
});

globalStyle('.quality-line', {
  display: 'flex',
  gap: '8px',
  flexWrap: 'wrap',
  margin: '2px 0 23px',
});

globalStyle('.tag', {
  display: 'inline-flex',
  alignItems: 'center',
  padding: '4px 10px',
  borderRadius: '6px',
  background: '#edf3ff',
  color: '#315caa',
  fontSize: '.72rem',
  fontWeight: '600',
  lineHeight: '1.5',
});

globalStyle('.tag.warn', {
  background: '#fff3dc',
  color: '#805100',
});

globalStyle('.tag.muted-tag', {
  background: '#f0f3f7',
  color: '#566983',
});

globalStyle('.card-divider', {
  height: '1px',
  background: 'var(--border)',
  margin: '0 0 20px',
});

globalStyle('.section-heading', {
  display: 'flex',
  justifyContent: 'space-between',
  alignItems: 'center',
  gap: '10px',
  marginBottom: '14px',
});

globalStyle('.section-heading h2,.section-heading h3', {
  margin: '0',
  fontSize: '1rem',
  fontWeight: '650',
});

globalStyle('.timeline', {
  display: 'flex',
  gap: '7px',
  overflowX: 'auto',
  padding: '0 0 10px',
  scrollbarWidth: 'thin',
  scrollbarColor: '#afc1dd #f1f5fb',
  maxWidth: '100%',
});

globalStyle('.time-slot', {
  display: 'flex',
  flex: '1',
  minWidth: '76px',
  flexDirection: 'column',
  alignItems: 'center',
  gap: '6px',
  padding: '12px 4px 9px',
  border: '1px solid #e4ebf4',
  borderRadius: '10px',
  background: '#f8fafd',
  color: '#53657d',
  fontSize: '.8rem',
});

globalStyle('.time-slot[aria-pressed=true]', {
  background: '#eef4ff',
  borderColor: '#3869d9',
  boxShadow: 'inset 0 0 0 1px #3869d9',
  color: '#244f9d',
});

globalStyle('.time-slot strong', {
  fontSize: '1.1rem',
  color: '#193450',
});

globalStyle('.slot-icon', {
  width: '33px',
  height: '33px',
});

globalStyle('.offset', {
  fontSize: '.6rem',
  whiteSpace: 'nowrap',
});

globalStyle('.weather-details', {
  borderTop: '1px solid var(--border)',
  marginTop: tokens.type.base,
});

globalStyle('.weather-details>summary', {
  display: 'flex',
  alignItems: 'center',
  justifyContent: 'space-between',
  padding: '17px 0',
  cursor: 'pointer',
  fontWeight: '600',
  fontSize: '.9rem',
  color: 'var(--blue)',
  listStyle: 'none',
});

globalStyle('.weather-details>summary::-webkit-details-marker', {
  display: 'none',
});

globalStyle('.weather-details[open]>summary span', {
  transform: 'rotate(45deg)',
});

globalStyle('.metrics-grid', {
  display: 'grid',
  gridTemplateColumns: 'repeat(3,minmax(0,1fr))',
  gap: '10px 22px',
  padding: '0 0 20px',
});

globalStyle('.metric', {
  display: 'flex',
  flexDirection: 'column',
  gap: '3px',
  borderTop: '1px solid #edf1f7',
  paddingTop: '12px',
  minWidth: '0',
});

globalStyle('.metric strong', {
  fontSize: '1.1rem',
});

globalStyle('.metric-note', {
  fontSize: '.65rem',
  color: '#61728a',
  lineHeight: '1.5',
  overflowWrap: 'anywhere',
});

globalStyle('.freshness', {
  display: 'flex',
  alignItems: 'center',
  justifyContent: 'space-between',
  gap: '15px',
  margin: '0 -30px',
  padding: '14px 30px',
  background: '#fafcfe',
  borderTop: '1px solid var(--border)',
  fontSize: '.69rem',
  color: 'var(--muted)',
});

globalStyle('.freshness .text-button', {
  fontSize: '.76rem',
  whiteSpace: 'nowrap',
});

globalStyle('.sidebar', {
  gridArea: 'sidebar',
  display: 'flex',
  flexDirection: 'column',
  gap: tokens.space.sectionGap,
});

globalStyle('.sidebar-card', {
  padding: '22px 20px',
});

globalStyle('.sidebar-card>.muted', {
  margin: '0 0 10px',
});

globalStyle('.location-item', {
  display: 'flex',
  flexDirection: 'column',
  alignItems: 'start',
  textAlign: 'left',
  width: '100%',
  minWidth: '0',
  minHeight: '53px',
  padding: '10px 8px',
  border: '0',
  borderRadius: '8px',
  background: 'transparent',
  lineHeight: '1.5',
  color: '#243b59',
  overflowWrap: 'anywhere',
});

globalStyle('.location-item:hover', {
  background: '#f1f5fc',
});

globalStyle('.location-item strong', {
  fontSize: '.87rem',
  fontWeight: '600',
});

globalStyle('.location-item span', {
  fontSize: '.72rem',
});

globalStyle('.empty-list', {
  fontSize: tokens.type.small,
  color: tokens.color.muted,
  padding: '9px 0',
  margin: '0',
});

globalStyle('.favorite-row', {
  display: 'flex',
  alignItems: 'center',
  gap: '3px',
});

globalStyle('.favorite-row .icon-button', {
  minWidth: tokens.size.infoTarget,
  minHeight: '36px',
  border: '0',
  fontSize: '1.2rem',
});
