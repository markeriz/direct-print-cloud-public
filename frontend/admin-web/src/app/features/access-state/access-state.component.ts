import { Component, inject } from '@angular/core';
import { RouterLink, ActivatedRoute } from '@angular/router';

@Component({
  standalone: true,
  imports: [RouterLink],
  template: `
    <main class="state">
      <h1>{{ route.snapshot.data['title'] }}</h1>
      <p role="status">{{ route.snapshot.data['message'] }}</p>
      <a routerLink="/login">Return to sign in</a>
    </main>
  `,
  styles: [`.state{max-width:640px;margin:12vh auto;padding:24px}`]
})
export class AccessStateComponent {
  readonly route = inject(ActivatedRoute);
}
