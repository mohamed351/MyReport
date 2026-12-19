import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// During development the React app runs on Vite (http://localhost:5300) and sends API and report-server
// requests to ASP.NET Core (http://localhost:5288). `npm run build` writes the app into the API's wwwroot.
const api = 'http://localhost:5288';

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5300, // Vite's usual 5173 can be inside a range Windows reserves (netsh interface ipv4 show excludedportrange protocol=tcp)
    proxy: {
      '/api': api,
      '/myreport': api,
    },
  },
  build: {
    outDir: '../Api/wwwroot',
    emptyOutDir: true,
    chunkSizeWarningLimit: 700, // the report viewer/designer is one ~550 kB chunk, loaded on first use
  },
});
