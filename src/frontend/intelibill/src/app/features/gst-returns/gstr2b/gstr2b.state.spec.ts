import { expect, it } from 'vitest';

import { ShopContextActions } from '../../../core/context/shop-context.actions';
import { firstPage, gstr2bActions, gstr2bFeature } from './gstr2b.state';

const scope = { userId: 'user', shopId: 'shop', epoch: 1 };
const period = '2026-11';
const reduce = gstr2bFeature.reducer;
const initial = () => reduce(undefined, gstr2bActions.selectPeriod({ period }));

it('drops an older response from the same report slice after the filter changes', () => {
  const first = reduce(initial(), gstr2bActions.read({ request: { kind: 'matches', id: 'first', period, scope, query: firstPage } }));
  const query = { ...firstPage, outcome: 'OnlyIn2B' as const };
  const second = reduce(first, gstr2bActions.read({ request: { kind: 'matches', id: 'second', period, scope, query } }));
  const stale = reduce(second, gstr2bActions.readSuccess({
    id: 'first',
    result: { kind: 'matches', value: { ...firstPage, total: 5, items: [] } },
  }));
  expect(stale).toBe(second);
  expect(stale.matchesQuery).toEqual(query);
});

it('discards case reads after opening another case or changing shops', () => {
  const selected = reduce(initial(), gstr2bActions.selectCase({ caseId: 'one' }));
  const loading = reduce(selected, gstr2bActions.read({ request: { kind: 'detail', id: 'read', period, scope, caseId: 'one' } }));
  const second = reduce(loading, gstr2bActions.selectCase({ caseId: 'two' }));
  const failure = gstr2bActions.readFailure({ kind: 'detail', id: 'read', error: 'old' });
  expect(reduce(second, failure)).toBe(second);
  const switched = reduce(loading, ShopContextActions.scopeChanged({ epoch: 2, reason: 'scope' }));
  expect(reduce(switched, failure)).toBe(switched);
  expect(switched.caseId).toBe('');
  expect(switched.period).toBe('');
});
