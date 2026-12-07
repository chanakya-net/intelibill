import { HttpErrorResponse } from '@angular/common/http';

/**
 * A refused blob request carries its problem body as a Blob, whose error code no reader can see. This reads it back
 * as JSON, keeping the status, so the code can be resolved like any other error; anything else is returned as given.
 */
export async function readBlobProblem(problem: unknown): Promise<unknown> {
  if (!(problem instanceof HttpErrorResponse) || !(problem.error instanceof Blob)) return problem;
  if (typeof problem.error.text !== 'function') return problem;
  try {
    const error: unknown = JSON.parse(await problem.error.text());
    return { error, status: problem.status };
  } catch {
    return problem;
  }
}
