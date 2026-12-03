// Production build. The API is served from the same site as the app, so the URL is relative: whichever address the
// page was opened on (www or not, any host), requests go to that same origin and need no CORS preflight.
export const environment = {
  production: true,
  apiBaseUrl: '/api/v1',
};
