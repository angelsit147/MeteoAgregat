import { globalStyle } from '@vanilla-extract/css';
import { tokens } from './tokens';

globalStyle('.geocoding-credit', {
  fontSize: '.65rem',
  color: tokens.color.muted,
  lineHeight: '1.5',
});

globalStyle('.geocoding-credit a', {
  color: '#526985',
});

globalStyle('.password-rules', {
  listStyle: 'none',
  padding: '0',
  margin: '-5px 0 20px',
  color: tokens.color.muted,
  fontSize: '.8rem',
  lineHeight: '1.7',
});

globalStyle('.password-rules li', {
  display: 'flex',
  gap: tokens.space.controlGap,
  alignItems: 'baseline',
});

globalStyle('.password-rules li[data-met=true]', {
  color: tokens.color.success,
});

globalStyle('.rule-icon', {
  width: tokens.type.base,
  flexShrink: '0',
  fontWeight: '700',
});

globalStyle('.password-match', {
  color: tokens.color.muted,
  fontSize: '.8rem',
  margin: '5px 0 0',
});

globalStyle('.password-match[data-matched=true]', {
  color: tokens.color.success,
});

globalStyle('.favorite-limit-note', {
  fontSize: '.8rem',
  margin: '8px 0',
  color: '#805100',
});

globalStyle('.favorite-counter', {
  fontVariantNumeric: 'tabular-nums',
});

globalStyle('.precipitation:not([hidden])', {
  display: 'flex',
  alignItems: 'center',
  gap: '4px',
  flexWrap: 'wrap',
  margin: '0 0 12px',
  fontSize: '.86rem',
});

globalStyle('.unavailable-slot', {
  opacity: '.7',
  cursor: 'default',
});

globalStyle('#timelineControls', {
  flexWrap: 'wrap',
  gap: '.3rem .7rem',
  margin: '.5rem 0',
});

globalStyle('#nearestNow', {
  vars: { '--nearest-background': tokens.color.background, '--nearest-text': tokens.color.text },
  flex: '0 0 auto',
  width: 'auto',
  minHeight: tokens.size.infoTarget,
  padding: '5px 12px',
  border: '1px solid var(--border)',
  borderRadius: '8px',
  background: 'var(--nearest-background)',
  color: 'var(--nearest-text)',
  fontSize: tokens.type.small,
  fontWeight: '600',
  lineHeight: '1.4',
  textDecoration: 'none',
  cursor: 'pointer',
  '@media': {
    '(prefers-color-scheme: dark)': {
      vars: { '--nearest-background': tokens.color.text, '--nearest-text': tokens.color.white },
    },
    [tokens.media.touch]: { minHeight: tokens.size.touchTarget },
    [tokens.media.mobile]: { minHeight: tokens.size.touchTarget },
  },
});

globalStyle('#nearestNow[aria-pressed=true]', {
  background: 'color-mix(in srgb, var(--blue) 10%, var(--nearest-background))',
  borderColor: 'color-mix(in srgb, var(--blue) 45%, var(--border))',
});

globalStyle('#nearestNow:hover', {
  background: 'color-mix(in srgb, var(--blue) 15%, var(--nearest-background))',
  borderColor: 'var(--blue)',
});

globalStyle('#nearestNow:focus-visible', {
  outline: '3px solid var(--blue)',
  outlineOffset: '3px',
});

globalStyle('.past-slot', {
  borderStyle: 'dashed',
  background: '#f0f4fa',
  color: '#314964',
});

globalStyle('.past-slot[aria-pressed=true]', {
  borderStyle: 'solid',
  background: '#e4efff',
  color: '#193d82',
});

globalStyle('.solar-day', {
  display: 'flex',
  alignItems: 'center',
  flexWrap: 'wrap',
  gap: '.5rem 1rem',
  margin: '.75rem 0',
  fontSize: '.9rem',
});

globalStyle('.source-popover', {
  maxHeight: 'calc(100dvh - 24px)',
  overflow: 'auto',
});

globalStyle('#condition', {
  display: 'flex',
  alignItems: 'center',
  gap: '.5rem',
  flexWrap: 'wrap',
});

globalStyle('.geocoding-credit', {
  display: 'flex',
  justifyContent: 'flex-end',
});

globalStyle('.geocoding-credit', {
  position: 'absolute',
  top: '4px',
  right: '6px',
  margin: '0',
  zIndex: '2',
});

globalStyle('.search-input', {
  paddingRight: '104px',
});

globalStyle('.search-widget:has(.search-input[aria-busy=true])::after', {
  right: '60px',
});

globalStyle('.temperature-value-row,.metric-value-row,.solar-value-row', {
  display: 'inline-flex',
  alignItems: 'center',
  gap: '4px',
});

globalStyle('.temperature-value-row', {
  whiteSpace: 'nowrap',
  flexShrink: '0',
});

globalStyle('.metric-value-row', {
  alignSelf: 'flex-start',
});

globalStyle('.metric-probability', {
  gridColumn: '1/-1',
});

globalStyle('.quality-line:empty', {
  display: 'none',
});

globalStyle('.source-info', {
  '@media': {
    [tokens.media.touch]: {
      width: tokens.size.touchTarget,
      height: tokens.size.touchTarget,
    },
  },
});

globalStyle('#temperatureSource', {
  display: 'inline-flex',
  alignItems: 'center',
});

globalStyle('#condition h3', {
  margin: '0',
  font: 'inherit',
});

globalStyle('.metric-explanation', {
  color: 'var(--muted)',
  fontSize: '.75rem',
});

globalStyle('.metric-explanation summary', {
  cursor: 'pointer',
});

globalStyle('.metric-explanation p', {
  margin: '.25rem 0 0',
});

globalStyle('.openweather-credit', {
  display: 'inline-flex',
  alignItems: 'center',
  gap: '6px',
  flexWrap: 'wrap',
});
globalStyle('.openweather-credit img', { display: 'block', objectFit: 'contain' });
globalStyle('.source-info', {
  '@media': {
    [tokens.media.mobile]: { width: tokens.size.touchTarget, height: tokens.size.touchTarget },
  },
});
