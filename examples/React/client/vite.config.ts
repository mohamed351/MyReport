import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// During development the React app runs on Vite (http://localhost:5301) and sends API and report-server
// requests to ASP.NET Core (http://localhost:5291). `npm run build` writes the app into the API's wwwroot.
const api = 'http://localhost:5291';

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5301, // Vite's usual 5173 can be inside a range Windows reserves (netsh interface ipv4 show excludedportrange protocol=tcp)
    proxy: {
      '/api': api, // the app's API and the reports (ReportsController at /api/reports)
    },
  },
  build: {
    outDir: '../Api/wwwroot',
    emptyOutDir: true,
    chunkSizeWarningLimit: 700, // the report viewer is one ~550 kB chunk, loaded only on the Reports page
  },
});
