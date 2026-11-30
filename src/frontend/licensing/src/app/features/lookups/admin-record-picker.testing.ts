import { of } from 'rxjs';
import { AdminLookupHttp } from './admin-lookup-http';
import { DebugElement, getDebugNode } from '@angular/core';
import { AdminRecordPickerComponent } from './admin-record-picker.component';

/** Supply the choice from the lookup child while exercising the parent workflow and its real form. */
export function chooseAdminRecord(root: HTMLElement, controlId: string, id: string): void {
  const host = root.querySelector(`#${controlId}`)?.closest('adm-record-picker');
  const node = host ? getDebugNode(host) : null;
  if (!(node instanceof DebugElement)) throw new Error('Missing record picker: ' + controlId);
  node.injector.get(AdminRecordPickerComponent).picked.emit(id ? { id, label: 'Selected record' } : null);
}

export const emptyAdminLookups = {
  provide: AdminLookupHttp,
  useValue: { read: () => of({ items: [], nextCursor: null }) },
};
