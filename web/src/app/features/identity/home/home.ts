import { Component, inject } from '@angular/core';
import { MatCardModule } from '@angular/material/card';
import { MatChipsModule } from '@angular/material/chips';
import { AuthService } from '../../../core/auth/auth.service';

@Component({
  selector: 'app-home',
  imports: [MatCardModule, MatChipsModule],
  templateUrl: './home.html',
})
export class Home {
  protected readonly auth = inject(AuthService);
}
