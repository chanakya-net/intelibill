import { HttpErrorResponse } from '@angular/common/http';
import { describe, expect, it } from 'vitest';

import { readBlobProblem } from './blob-problem.util';

describe('readBlobProblem', () => {
  it('reads a JSON problem body sent as a Blob, keeping the status', async () => {
    const body = new Blob([JSON.stringify({ code: 'Gstr3b.ExportFiledUnavailable' })], { type: 'application/json' });

    await expect(readBlobProblem(new HttpErrorResponse({ status: 409, error: body }))).resolves.toEqual({
      error: { code: 'Gstr3b.ExportFiledUnavailable' },
      status: 409,
    });
  });

  it('returns any other error as given', async () => {
    const unreadable = new HttpErrorResponse({ status: 500, error: new Blob(['not json']) });
    const plain = new HttpErrorResponse({ status: 400, error: { code: 'X.Y' } });

    await expect(readBlobProblem(unreadable)).resolves.toBe(unreadable);
    await expect(readBlobProblem(plain)).resolves.toBe(plain);
    await expect(readBlobProblem(null)).resolves.toBeNull();
  });
});
