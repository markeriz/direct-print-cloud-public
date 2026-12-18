import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { PrintersComponent } from './printers.component';

describe('PrintersComponent', () => {
  let http: HttpTestingController;
  let auth: AuthService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [PrintersComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    http = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
    auth.authenticated.set(true);
    auth.organizationId.set('organization-id');
  });

  afterEach(() => http.verify());

  it('creates a printer once and surfaces the Backend response', () => {
    auth.organizationRole.set('Owner');
    const fixture = TestBed.createComponent(PrintersComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/printers?page=1&pageSize=100').flush([]);
    http.expectOne('/api/v1/agents?page=1&pageSize=100').flush([]);

    const component = fixture.componentInstance;
    component.beginCreate();
    component.form.setValue({
      name: 'Office printer',
      description: 'First floor',
      agentId: '',
      externalPrinterIdentifier: 'printer-01'
    });
    component.save();
    component.save();
    const requests = http.match(request => request.url === '/api/v1/printers' && request.method === 'POST');
    expect(requests).toHaveLength(1);
    expect(requests[0].request.body).toEqual({
      name: 'Office printer',
      description: 'First floor',
      agentId: null,
      externalPrinterIdentifier: 'printer-01'
    });
    requests[0].flush({
      id: 'printer-id',
      name: 'Office printer',
      description: 'First floor',
      agentId: null,
      externalPrinterIdentifier: 'printer-01',
      isActive: false,
      approvalStatus: 'Pending'
    });

    expect(component.printers).toHaveLength(1);
    expect(component.success).toBe('Printer saved.');
    expect(component.saving).toBe(false);
  });

  it('does not expose mutation controls to a User role', () => {
    auth.organizationRole.set('User');
    const fixture = TestBed.createComponent(PrintersComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/printers?page=1&pageSize=100').flush([]);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).not.toContain('Add printer');
    fixture.componentInstance.beginCreate();
    expect(fixture.componentInstance.formVisible).toBe(false);
    http.expectNone(request => request.url === '/api/v1/agents?page=1&pageSize=100');
  });

  it('updates all editable configuration fields through the Backend PATCH contract', () => {
    auth.organizationRole.set('Admin');
    const fixture = TestBed.createComponent(PrintersComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/printers?page=1&pageSize=100').flush([{
      id: 'printer-id',
      name: 'Old name',
      description: 'Old description',
      agentId: null,
      externalPrinterIdentifier: 'printer-01',
      isActive: true,
      approvalStatus: 'AppApproved'
    }]);
    http.expectOne('/api/v1/agents?page=1&pageSize=100').flush([]);

    const component = fixture.componentInstance;
    component.beginEdit(component.printers[0]);
    component.form.setValue({
      name: 'New name',
      description: 'New description',
      agentId: '',
      externalPrinterIdentifier: 'printer-02'
    });
    component.save();
    const request = http.expectOne('/api/v1/printers/printer-id');
    expect(request.request.method).toBe('PATCH');
    expect(request.request.body).toEqual({
      name: 'New name',
      description: 'New description',
      agentId: null,
      externalPrinterIdentifier: 'printer-02',
      isActive: true
    });
    request.flush({
      id: 'printer-id',
      name: 'New name',
      description: 'New description',
      agentId: null,
      externalPrinterIdentifier: 'printer-02',
      isActive: true,
      approvalStatus: 'AppApproved'
    });

    expect(component.printers[0].name).toBe('New name');
    expect(component.printers[0].externalPrinterIdentifier).toBe('printer-02');
  });

  it('reports server authorization failures on approval', () => {
    auth.organizationRole.set('Admin');
    const fixture = TestBed.createComponent(PrintersComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/printers?page=1&pageSize=100').flush([{
      id: 'printer-id',
      name: 'Pending printer',
      description: null,
      agentId: null,
      externalPrinterIdentifier: null,
      isActive: false,
      approvalStatus: 'Pending'
    }]);
    http.expectOne('/api/v1/agents?page=1&pageSize=100').flush([]);

    fixture.componentInstance.approve(fixture.componentInstance.printers[0]);
    http.expectOne(request => request.url === '/api/v1/printers/printer-id/approve')
      .flush({}, { status: 403, statusText: 'Forbidden' });
    expect(fixture.componentInstance.error).toContain('permission');
    expect(fixture.componentInstance.success).toBe('');
  });
});
