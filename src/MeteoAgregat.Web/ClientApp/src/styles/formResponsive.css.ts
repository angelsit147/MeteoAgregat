import { globalStyle } from '@vanilla-extract/css';
import { tokens } from './tokens';

// Адаптивні правила узгоджують розміщення форм і профілю на вузьких екранах.
globalStyle('.profile-grid', {
  '@media': {
    [tokens.media.tablet]: {
      gridTemplateColumns: '1fr',
    },
  },
});

globalStyle('.profile-favorites', {
  '@media': {
    [tokens.media.tablet]: {
      order: '2',
    },
  },
});

globalStyle('.auth-shell', {
  '@media': {
    [tokens.media.tablet]: {
      paddingTop: tokens.size.touchTarget,
    },
  },
});

globalStyle('.terms-shell .form-card', {
  '@media': {
    [tokens.media.tablet]: {
      padding: tokens.space.pageInset,
    },
  },
});

globalStyle('.profile-shell .page-intro', {
  '@media': {
    [tokens.media.tablet]: {
      alignItems: 'start',
    },
  },
});

globalStyle('.profile-shell .page-intro>.button', {
  '@media': {
    [tokens.media.tablet]: {
      whiteSpace: 'nowrap',
      fontSize: '.76rem',
    },
  },
});

globalStyle('.auth-shell', {
  '@media': {
    [tokens.media.mobile]: {
      padding: '30px 16px 40px',
      minHeight: 'calc(100vh - 220px)',
    },
  },
});

globalStyle('.auth-card', {
  '@media': {
    [tokens.media.mobile]: {
      padding: '27px 23px',
    },
  },
});

globalStyle('.auth-card h1', {
  '@media': {
    [tokens.media.mobile]: {
      fontSize: '1.6rem',
    },
  },
});

globalStyle('.auth-card>.muted', {
  '@media': {
    [tokens.media.mobile]: {
      fontSize: '.85rem',
    },
  },
});

globalStyle('.auth-links', {
  '@media': {
    [tokens.media.mobile]: {
      fontSize: '.78rem',
    },
  },
});

globalStyle('.profile-shell .page-intro', {
  '@media': {
    [tokens.media.mobile]: {
      flexDirection: 'column',
      gap: '10px',
    },
  },
});

globalStyle('.profile-shell .page-intro>.button', {
  '@media': {
    [tokens.media.mobile]: {
      alignSelf: 'end',
    },
  },
});

globalStyle('.form-card', {
  '@media': {
    [tokens.media.mobile]: {
      padding: '23px 20px',
    },
  },
});

globalStyle('.terms-shell .form-card', {
  '@media': {
    [tokens.media.mobile]: {
      padding: '24px 20px',
    },
  },
});

globalStyle('.terms-shell h1', {
  '@media': {
    [tokens.media.mobile]: {
      fontSize: '1.6rem',
    },
  },
});

globalStyle('.form-actions', {
  '@media': {
    [tokens.media.mobile]: {
      alignItems: 'stretch',
      flexDirection: 'column',
    },
  },
});

globalStyle('.form-actions .button', {
  '@media': {
    [tokens.media.mobile]: {
      width: '100%',
    },
  },
});

globalStyle('dialog', {
  '@media': {
    [tokens.media.mobile]: {
      padding: '25px 22px',
    },
  },
});

globalStyle('.profile-grid', {
  '@media': {
    [tokens.media.mobile]: {
      gap: tokens.space.sectionGap,
    },
  },
});

globalStyle('body[data-page]:not([data-page=home]):not([data-page=profile]) nav a:first-child', {
  '@media': {
    [tokens.media.mobile]: {
      display: 'block',
    },
  },
});
