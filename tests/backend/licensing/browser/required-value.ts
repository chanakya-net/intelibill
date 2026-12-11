/** Fail at the fixture lookup when a value required by the scenario is missing. */
export function requiredValue<T>(value: T): NonNullable<T> {
  if (value == null) {
    throw new Error('Expected a value from the test fixture.');
  }
  return value;
}
