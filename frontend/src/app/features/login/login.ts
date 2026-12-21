import { Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { errorMessage } from '../../core/http';
import { User } from '../../core/models';

@Component({
  selector: 'app-login',
  imports: [FormsModule],
  template: `
    <div class="login">
      <div class="card">
        <div class="brand big">CHUBB <span>APAC Claims</span></div>
        <form (ngSubmit)="submit()">
          <label>Email <input name="email" type="email" [(ngModel)]="email" required autocomplete="username" /></label>
          <label>Password <input name="password" type="password" [(ngModel)]="password" required autocomplete="current-password" /></label>
          @if (error()) { <p class="error">{{ error() }}</p> }
          <button class="primary" [disabled]="busy()">{{ busy() ? 'Signing in…' : 'Sign in' }}</button>
        </form>
      </div>
      <div class="card">
        <h3>Demo accounts <small class="muted">(password: Passw0rd!)</small></h3>
        <table>
          @for (u of demoUsers(); track u.id) {
            <tr class="clickable" (click)="pick(u)">
              <td>{{ u.displayName }}</td><td>{{ u.role }}</td><td>{{ u.market ?? '' }}</td><td class="muted">{{ u.email }}</td>
            </tr>
          }
        </table>
      </div>
    </div>
  `,
})
export class Login implements OnInit {
  private auth = inject(AuthService);
  private api = inject(ApiService);
  email = '';
  password = '';
  busy = signal(false);
  error = signal('');
  demoUsers = signal<User[]>([]);

  ngOnInit() {
    this.api.demoUsers().subscribe({ next: u => this.demoUsers.set(u), error: e => this.error.set(errorMessage(e)) });
  }

  pick(u: User) { this.email = u.email; this.password = 'Passw0rd!'; this.submit(); }

  async submit() {
    this.busy.set(true);
    this.error.set('');
    try {
      await this.auth.login(this.email, this.password);
    } catch (e) {
      this.error.set(errorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }
}
