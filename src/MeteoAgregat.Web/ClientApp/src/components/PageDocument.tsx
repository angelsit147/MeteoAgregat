import { AppLayout } from './AppLayout.tsx';
import { Terms } from '../Terms.tsx';
import { Privacy } from '../Privacy.tsx';

// Повний документ умов або приватності формується під час збірки без виконання JavaScript.
export function TermsDocument({ privacy = false }: { privacy?: boolean } = {}) {
  return (
    <html lang="uk">
      <head>
        <meta charSet="utf-8" />
        <meta name="viewport" content="width=device-width,initial-scale=1" />
        <title>
          {privacy ? 'Політика приватності — MeteoAgregat' : 'Про сервіс та умови — MeteoAgregat'}
        </title>
        <link rel="icon" type="image/svg+xml" href="/assets/brand.svg" />
        <link rel="stylesheet" href="/assets/react/client.css" />
      </head>
      <body>
        <AppLayout page="terms">{privacy ? <Privacy /> : <Terms />}</AppLayout>
      </body>
    </html>
  );
}
