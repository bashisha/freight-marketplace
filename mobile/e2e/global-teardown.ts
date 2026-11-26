import { spawnSync } from 'node:child_process';

/**
 * Drops databases left by earlier e2e runs (LocalDB). This run's own database is still open by its API at teardown
 * time, so the next run removes it. Bounded by a timeout and skipped quietly if sqlcmd isn't installed.
 */
export default function globalTeardown(): void {
  const current = (process.env['E2E_DB'] ?? '').replace(/'/g, '');
  const sql = `SET LOCK_TIMEOUT 5000;
DECLARE @n sysname, @s nvarchar(400);
DECLARE c CURSOR LOCAL FAST_FORWARD FOR SELECT name FROM sys.databases WHERE name LIKE 'freight[_]e2e[_]%' AND name <> '${current}';
OPEN c; FETCH NEXT FROM c INTO @n;
WHILE @@FETCH_STATUS = 0 BEGIN SET @s = N'DROP DATABASE ' + QUOTENAME(@n); BEGIN TRY EXEC (@s) END TRY BEGIN CATCH END CATCH; FETCH NEXT FROM c INTO @n; END`;
  spawnSync('sqlcmd', ['-S', '(localdb)\\MSSQLLocalDB', '-Q', sql], { stdio: 'ignore', timeout: 60_000 });
}
