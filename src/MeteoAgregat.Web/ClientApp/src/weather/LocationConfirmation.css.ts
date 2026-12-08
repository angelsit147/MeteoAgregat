import { globalStyle } from '@vanilla-extract/css';
import { tokens } from '../styles/tokens';

// Обмеження висоти та прокручування зберігають доступ до дій за довгого тексту й масштабу.
globalStyle('.location-confirmation', {
  margin: 'auto',
  maxHeight: 'calc(100% - 32px)',
  overflowY: 'auto',
  overflowWrap: 'anywhere',
  '@media': {
    '(prefers-color-scheme: dark)': {
      background: tokens.color.text,
      color: tokens.color.white,
    },
  },
});
globalStyle('.location-confirmation > .icon-button', {
  float: 'right',
  display: 'grid',
  placeItems: 'center',
  padding: '0',
});
globalStyle('.location-confirmation .form-actions', { flexWrap: 'wrap' });
