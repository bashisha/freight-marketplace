import { spawnSync } from 'node:child_process';

/** Drops this run's throwaway database (LocalDB). Skipped quietly if sqlcmd isn't installed. */
export default function globalTeardown(): void {
  const db = process.env['E2E_DB'];
  if (!db || !/^freight_e2e_\d+$/.test(db)) return;
  spawnSync('sqlcmd', ['-S', '(localdb)\MSSQLLocalDB', '-Q',
    `IF DB_ID('${db}') IS NOT NULL BEGIN ALTER DATABASE [${db}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [${db}]; END`], { stdio: 'ignore' });
}
