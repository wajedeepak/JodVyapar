import { defineConfig } from 'vitest/config';

// Loaded by `ng test` (angular.json: "runnerConfig": true). The Angular builder supplies everything else.
// The first test in a file pays for compiling its components while other workers do the same, which can pass
// Vitest's 5 s default on a busy machine; 20 s keeps that from failing the run.
export default defineConfig({
  test: {
    testTimeout: 20_000,
  },
});
