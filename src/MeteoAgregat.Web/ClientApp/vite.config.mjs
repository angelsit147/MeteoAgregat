import { defineConfig } from 'vite';
import { vanillaExtractPlugin } from '@vanilla-extract/vite-plugin';
import { createElement } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { TermsDocument } from './src/components/PageDocument.tsx';
export default defineConfig({
  publicDir: false,
  plugins: [
    vanillaExtractPlugin(),
    {
      name: 'render-service-terms',
      generateBundle() {
        this.emitFile({
          type: 'asset',
          fileName: 'privacy.html',
          source:
            '<!doctype html>' +
            renderToStaticMarkup(createElement(TermsDocument, { privacy: true })),
        });
        this.emitFile({
          type: 'asset',
          fileName: 'terms.html',
          source: '<!doctype html>' + renderToStaticMarkup(createElement(TermsDocument)),
        });
      },
    },
  ],
  build: {
    outDir: '../wwwroot/assets/react',
    emptyOutDir: false,
    cssCodeSplit: false,
    rollupOptions: {
      input: 'src/client.tsx',
      preserveEntrySignatures: 'strict',
      output: {
        entryFileNames: 'client.js',
        codeSplitting: false,
        assetFileNames: (asset) =>
          asset.names.some((n) => n.endsWith('.css')) ? 'client.css' : '[name][extname]',
      },
    },
  },
  define: { 'process.env.NODE_ENV': JSON.stringify('production') },
});
