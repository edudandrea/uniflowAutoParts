const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const config = fs.readFileSync(path.join(__dirname, '../front/nginx.conf'), 'utf8');
const csp = config.match(/add_header Content-Security-Policy "([^"]+)" always;/)[1];
const frontendHeaders = type => ({ 'Content-Type': type, 'Content-Security-Policy': csp });
let savedCertificate;

function fixtureCertificateResponse(req, res, pathname) {
  if (pathname !== '/api/fiscal/certificado') return false;
  if (req.method === 'GET') {
    if (savedCertificate) res.writeHead(200, { 'Content-Type': 'application/json' }).end(JSON.stringify(savedCertificate));
    else res.writeHead(204).end();
    return true;
  }
  if (req.method !== 'PUT') return false;
  const chunks = [];
  req.on('data', chunk => { chunks.push(chunk); });
  req.on('end', async () => {
    const form = await new Response(Buffer.concat(chunks), { headers: req.headers }).formData();
    assert.equal(form.get('password'), 'fixture-only');
    const certificate = form.get('arquivo');
    assert.equal(certificate.name, 'fixture.pfx');
    assert.equal(await certificate.text(), 'browser-fixture-only');
    savedCertificate = { nomeArquivo: 'fixture.pfx', validade: '2035-01-01T00:00:00Z' };
    res.writeHead(200, { 'Content-Type': 'application/json' }).end(JSON.stringify(savedCertificate));
  });
  return true;
}

async function loadFiscalCertificate(send, evaluate, waitFor, origin, destination) {
  await send('Page.navigate', { url: origin + '/app/configuracoes/certificado-digital' });
  await waitFor('!!document.querySelector(".upload-fields input:not(:disabled)")');
  await evaluate(`(() => {
    const file = document.querySelector('.upload-fields input[type="file"]');
    const transfer = new DataTransfer();
    transfer.items.add(new File(['browser-fixture-only'], 'fixture.pfx'));
    file.files = transfer.files;
    file.dispatchEvent(new Event('change', { bubbles: true }));
    const password = document.querySelector('.upload-fields input[type="password"]');
    password.value = 'fixture-only';
    password.dispatchEvent(new Event('input', { bubbles: true }));
    document.querySelector('.upload-fields').closest('form').querySelector('button[type="submit"]').click();
    return true;
  })()`);
  await waitFor("document.querySelector('.certificate-visual')?.textContent.includes('cadastrado')");
  const beforeReload = await evaluate('performance.timeOrigin');
  await send('Page.reload', {});
  await waitFor(`performance.timeOrigin !== ${beforeReload} && document.querySelector('.certificate-details')?.textContent.includes('fixture.pfx')`);
  assert.equal(await evaluate("Object.keys(localStorage).some(key => key.startsWith('uniflow:certificado:empresa-'))"), false);
  await send('Page.navigate', { url: origin + destination });
}

async function navigateInApp(evaluate, destination) {
  await evaluate(`document.querySelector('a[href="${destination}"]').click(); true`);
}

module.exports = { frontendHeaders, fixtureCertificateResponse, loadFiscalCertificate, navigateInApp };
