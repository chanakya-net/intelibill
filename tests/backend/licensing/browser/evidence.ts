import { format } from 'node:util';

export function writeEvidence(message: string, ...values: unknown[]): void {
  process.stdout.write(format(message, ...values) + '\n');
}
