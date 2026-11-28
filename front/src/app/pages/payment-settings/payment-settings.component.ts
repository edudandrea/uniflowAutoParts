import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService } from '../../core/api.service';
import { PaymentMethod, PaymentType, paymentTypes } from '../../core/payment.models';
import { AppIconComponent } from '../../shared/app-icon/app-icon.component';

@Component({
  selector: 'app-payment-settings',
  imports: [AppIconComponent, FormsModule],
  templateUrl: './payment-settings.component.html',
  styleUrl: './payment-settings.component.scss',
})
export class PaymentSettingsComponent {
  private readonly api = inject(ApiService);
  protected readonly types = paymentTypes;
  protected readonly methods = signal<PaymentMethod[]>([]);
  protected readonly editing = signal<PaymentMethod | null>(null);
  protected readonly busy = signal(false);
  protected readonly message = signal('');
  protected readonly error = signal('');
  protected readonly loaded = signal(false);

  constructor() { this.load(); }

  protected load(): void {
    this.busy.set(true);
    this.error.set('');
    this.api.listarFormasPagamento().subscribe({
      next: methods => { this.methods.set(methods); this.loaded.set(true); this.busy.set(false); },
      error: () => { this.error.set('Não foi possível carregar as formas de pagamento.'); this.busy.set(false); },
    });
  }

  protected method(type: PaymentType): PaymentMethod | undefined {
    return this.methods().find(m => m.tipo === type);
  }

  protected edit(type: PaymentType): void {
    this.message.set('');
    this.error.set('');
    const saved = this.method(type);
    this.editing.set(saved ? { ...saved } : { tipo: type, ativa: true, chavePix: null, nomeRecebedor: null, cidadeRecebedor: null });
  }

  protected save(method: PaymentMethod): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.api.salvarFormaPagamento(method).subscribe({
      next: saved => {
        this.methods.update(methods => [...methods.filter(m => m.tipo !== saved.tipo), saved]);
        this.editing.set(null);
        this.message.set('Forma de pagamento salva.');
        this.busy.set(false);
      },
      error: error => {
        this.error.set(typeof error.error === 'string' ? error.error : 'Não foi possível salvar a forma de pagamento.');
        this.busy.set(false);
      },
    });
  }
}
