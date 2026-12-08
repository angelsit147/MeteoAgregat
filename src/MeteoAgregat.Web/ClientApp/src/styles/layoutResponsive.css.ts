import { globalStyle } from '@vanilla-extract/css';
import { tokens } from './tokens';

// Адаптивні правила послідовно уточнюють геометрію прогнозу для різної ширини вікна.
globalStyle('.page-shell', {
  '@media': {
    [tokens.media.wide]: {
      paddingTop: '50px',
      paddingBottom: '70px',
    },
  },
});

globalStyle('.page-intro', {
  '@media': {
    [tokens.media.wide]: {
      marginBottom: '34px',
    },
  },
});

globalStyle('.weather-card', {
  '@media': {
    [tokens.media.wide]: {
      paddingTop: tokens.size.infoTarget,
    },
  },
});

globalStyle('.weather-hero', {
  '@media': {
    [tokens.media.wide]: {
      padding: '30px 0',
    },
  },
});

globalStyle('.site-header', {
  '@media': {
    [tokens.media.wide]: {
      height: '92px',
    },
  },
});

globalStyle('.edition', {
  '@media': {
    [tokens.media.compact]: {
      display: 'none',
    },
  },
});

globalStyle('.weather-layout', {
  '@media': {
    [tokens.media.compact]: {
      gridTemplateColumns: 'minmax(0,1fr) 240px',
      gap: tokens.space.sectionGap,
    },
  },
});

globalStyle('.sidebar-card', {
  '@media': {
    [tokens.media.compact]: {
      padding: '18px 14px',
    },
  },
});

globalStyle('.weather-card', {
  '@media': {
    [tokens.media.compact]: {
      padding: '24px 22px 0',
    },
  },
});

globalStyle('.freshness', {
  '@media': {
    [tokens.media.compact]: {
      margin: '0 -22px',
      padding: '12px 22px',
    },
  },
});

globalStyle('.weather-icon', {
  '@media': {
    [tokens.media.compact]: {
      width: '130px',
      height: '130px',
    },
  },
});

globalStyle('.temperature', {
  '@media': {
    [tokens.media.compact]: {
      fontSize: '4.8rem',
      gap: '15px',
    },
  },
});

globalStyle('.metrics-grid', {
  '@media': {
    [tokens.media.compact]: {
      gridTemplateColumns: 'repeat(2,minmax(0,1fr))',
    },
  },
});

globalStyle('.site-header', {
  '@media': {
    [tokens.media.tablet]: {
      height: '74px',
      padding: '0 22px',
    },
  },
});

globalStyle('.weather-layout', {
  '@media': {
    [tokens.media.tablet]: {
      gridTemplateColumns: '1fr',
      gridTemplateAreas: '"forecast" "sidebar" "credits"',
      gridTemplateRows: 'auto',
    },
  },
});

globalStyle('.sidebar', {
  '@media': {
    [tokens.media.tablet]: {
      display: 'grid',
      gridTemplateColumns: '1fr 1fr',
      gap: tokens.type.base,
    },
  },
});

globalStyle('.page-shell', {
  '@media': {
    [tokens.media.tablet]: {
      padding: '30px 22px 40px',
    },
  },
});

globalStyle('.page-intro .muted', {
  '@media': {
    [tokens.media.tablet]: {
      fontSize: '.9rem',
    },
  },
});

globalStyle('.search-panel', {
  '@media': {
    [tokens.media.tablet]: {
      marginBottom: '22px',
    },
  },
});

globalStyle('.empty-card', {
  '@media': {
    [tokens.media.tablet]: {
      minHeight: '390px',
    },
  },
});

globalStyle('.weather-card', {
  '@media': {
    [tokens.media.tablet]: {
      padding: '25px 26px 0',
    },
  },
});

globalStyle('.freshness', {
  '@media': {
    [tokens.media.tablet]: {
      margin: '0 -26px',
      padding: '14px 26px',
    },
  },
});

globalStyle('.weather-icon', {
  '@media': {
    [tokens.media.tablet]: {
      width: '150px',
      height: '150px',
    },
  },
});

globalStyle('.site-footer', {
  '@media': {
    [tokens.media.tablet]: {
      padding: '22px',
    },
  },
});

globalStyle('.site-header', {
  '@media': {
    [tokens.media.mobile]: {
      height: '68px',
      padding: '0 18px',
    },
  },
});

globalStyle('.brand', {
  '@media': {
    [tokens.media.mobile]: {
      fontSize: '1.05rem',
      gap: '8px',
    },
  },
});

globalStyle('.brand img', {
  '@media': {
    [tokens.media.mobile]: {
      width: '29px',
      height: '29px',
    },
  },
});

globalStyle('nav', {
  '@media': {
    [tokens.media.mobile]: {
      gap: tokens.type.base,
    },
  },
});

globalStyle('nav a', {
  '@media': {
    [tokens.media.mobile]: {
      fontSize: '.8rem',
    },
  },
});

globalStyle('nav a:first-child', {
  '@media': {
    [tokens.media.mobile]: {
      display: 'none',
    },
  },
});

globalStyle('.page-shell', {
  '@media': {
    [tokens.media.mobile]: {
      padding: '25px 16px 32px',
    },
  },
});

globalStyle('.page-intro', {
  '@media': {
    [tokens.media.mobile]: {
      marginBottom: '22px',
    },
  },
});

globalStyle('.page-intro h1', {
  '@media': {
    [tokens.media.mobile]: {
      fontSize: '1.75rem',
    },
  },
});

globalStyle('.eyebrow', {
  '@media': {
    [tokens.media.mobile]: {
      fontSize: '.6rem',
    },
  },
});

globalStyle('.search-panel', {
  '@media': {
    [tokens.media.mobile]: {
      flexDirection: 'column',
      gap: tokens.space.controlGap,
    },
  },
});

globalStyle('.search-widget', {
  '@media': {
    [tokens.media.mobile]: {
      width: '100%',
    },
  },
});

globalStyle('.search-panel>.button', {
  '@media': {
    [tokens.media.mobile]: {
      minHeight: '44px',
      alignSelf: 'end',
      padding: '8px 14px',
    },
  },
});

globalStyle('.search-input', {
  '@media': {
    [tokens.media.mobile]: {
      height: '52px',
      fontSize: '.93rem',
    },
  },
});

globalStyle('.empty-card', {
  '@media': {
    [tokens.media.mobile]: {
      minHeight: '370px',
      padding: '35px 21px',
    },
  },
});

globalStyle('.empty-card h2', {
  '@media': {
    [tokens.media.mobile]: {
      fontSize: '1.5rem',
    },
  },
});

globalStyle('.empty-card p', {
  '@media': {
    [tokens.media.mobile]: {
      fontSize: '.86rem',
    },
  },
});

globalStyle('.day-tabs', {
  '@media': {
    [tokens.media.mobile]: {
      gap: '5px',
    },
  },
});

globalStyle('.day-tab', {
  '@media': {
    [tokens.media.mobile]: {
      padding: '10px 2px',
      fontSize: '.65rem',
      minHeight: '86px',
    },
  },
});

globalStyle('.day-tab strong', {
  '@media': {
    [tokens.media.mobile]: {
      fontSize: '.72rem',
    },
  },
});

globalStyle('.weather-card', {
  '@media': {
    [tokens.media.mobile]: {
      padding: '21px 18px 0',
      borderRadius: '14px',
    },
  },
});

globalStyle('.location-heading h2', {
  '@media': {
    [tokens.media.mobile]: {
      fontSize: '1.5rem',
    },
  },
});

globalStyle('.weather-hero', {
  '@media': {
    [tokens.media.mobile]: {
      padding: '21px 0',
      gap: '6px',
    },
  },
});

globalStyle('.temperature', {
  '@media': {
    [tokens.media.mobile]: {
      fontSize: '4.1rem',
      gap: '12px',
      alignItems: 'start',
      flexDirection: 'column',
    },
  },
});

globalStyle('.unit-switch', {
  '@media': {
    [tokens.media.mobile]: {
      fontSize: '.85rem',
      gap: '0',
    },
  },
});

globalStyle('.unit-switch button', {
  '@media': {
    [tokens.media.mobile]: {
      minWidth: '36px',
      minHeight: '33px',
    },
  },
});

globalStyle('.weather-icon', {
  '@media': {
    [tokens.media.mobile]: {
      width: '112px',
      height: '112px',
    },
  },
});

globalStyle('.weather-hero h3', {
  '@media': {
    [tokens.media.mobile]: {
      fontSize: '1.04rem',
    },
  },
});

globalStyle('.weather-hero p', {
  '@media': {
    [tokens.media.mobile]: {
      fontSize: '.78rem',
    },
  },
});

globalStyle('.quality-line', {
  '@media': {
    [tokens.media.mobile]: {
      gap: '5px',
    },
  },
});

globalStyle('.tag', {
  '@media': {
    [tokens.media.mobile]: {
      fontSize: '.64rem',
      padding: '4px 8px',
    },
  },
});

globalStyle('.time-slot', {
  '@media': {
    [tokens.media.mobile]: {
      minWidth: '72px',
    },
  },
});

globalStyle('.timeline', {
  '@media': {
    [tokens.media.mobile]: {
      marginRight: '-4px',
    },
  },
});

globalStyle('.freshness', {
  '@media': {
    [tokens.media.mobile]: {
      margin: '0 -18px',
      padding: '12px 18px',
      flexDirection: 'column',
      alignItems: 'start',
      gap: '3px',
    },
  },
});

globalStyle('.sidebar', {
  '@media': {
    [tokens.media.mobile]: {
      display: 'flex',
    },
  },
});

globalStyle('.sidebar-card', {
  '@media': {
    [tokens.media.mobile]: {
      padding: tokens.space.sectionGap,
    },
  },
});

globalStyle('.metrics-grid', {
  '@media': {
    [tokens.media.mobile]: {
      gap: '13px',
    },
  },
});

globalStyle('.metric-note', {
  '@media': {
    [tokens.media.mobile]: {
      fontSize: '.62rem',
    },
  },
});

globalStyle('.site-footer', {
  '@media': {
    [tokens.media.mobile]: {
      padding: '22px 18px',
      flexDirection: 'column',
      gap: tokens.space.controlGap,
      fontSize: '.68rem',
    },
  },
});

globalStyle('.notice', {
  '@media': {
    [tokens.media.mobile]: {
      padding: '12px 14px',
      fontSize: '.8rem',
    },
  },
});

globalStyle('*,*::before,*::after', {
  '@media': {
    [tokens.media.reducedMotion]: {
      animationDuration: '.01ms!important',
      animationIterationCount: '1!important',
      transition: 'none!important',
      scrollBehavior: 'auto !important' as 'auto',
    },
  },
});

globalStyle('.site-header', {
  '@media': {
    [tokens.media.desktop]: {
      height: '80px',
    },
  },
});

globalStyle('.page-shell', {
  '@media': {
    [tokens.media.desktop]: {
      paddingTop: '30px',
    },
  },
});

globalStyle('.page-intro', {
  '@media': {
    [tokens.media.desktop]: {
      marginBottom: '22px',
    },
  },
});

globalStyle('.page-intro h1', {
  '@media': {
    [tokens.media.desktop]: {
      fontSize: '2.4rem',
      marginBottom: '8px',
    },
  },
});

globalStyle('.page-intro .eyebrow', {
  '@media': {
    [tokens.media.desktop]: {
      marginBottom: '8px',
    },
  },
});

globalStyle('.search-panel', {
  '@media': {
    [tokens.media.desktop]: {
      marginBottom: tokens.space.sectionGap,
    },
  },
});

globalStyle('.day-tab', {
  '@media': {
    [tokens.media.desktop]: {
      minHeight: '88px',
      padding: '10px 5px',
    },
  },
});

globalStyle('.weather-card', {
  '@media': {
    [tokens.media.desktop]: {
      paddingTop: '24px',
    },
  },
});

globalStyle('.weather-hero', {
  '@media': {
    [tokens.media.desktop]: {
      padding: '15px 0',
    },
  },
});

globalStyle('.temperature', {
  '@media': {
    [tokens.media.desktop]: {
      fontSize: '5.2rem',
    },
  },
});

globalStyle('.weather-hero h3', {
  '@media': {
    [tokens.media.desktop]: {
      marginTop: '10px',
    },
  },
});

globalStyle('.quality-line', {
  '@media': {
    [tokens.media.desktop]: {
      marginBottom: '15px',
    },
  },
});

globalStyle('.card-divider', {
  '@media': {
    [tokens.media.desktop]: {
      marginBottom: '15px',
    },
  },
});

globalStyle('.time-slot', {
  '@media': {
    [tokens.media.desktop]: {
      paddingTop: tokens.space.controlGap,
      paddingBottom: '7px',
      gap: '3px',
    },
  },
});

globalStyle('.weather-details>summary', {
  '@media': {
    [tokens.media.desktop]: {
      paddingTop: '14px',
      paddingBottom: '14px',
    },
  },
});

globalStyle('.freshness', {
  '@media': {
    [tokens.media.desktop]: {
      paddingTop: '11px',
      paddingBottom: '11px',
    },
  },
});
