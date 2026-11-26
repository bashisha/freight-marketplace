import { Component, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';

/** Stand-in for screens built in later tasks. */
@Component({
  selector: 'adm-placeholder',
  template: '<h1>{{ title }}</h1><p>Coming in a later step of this build.</p>',
})
export class PlaceholderPage {
  readonly title = (inject(ActivatedRoute).snapshot.data['title'] as string) ?? '';
}
