const contactForm = document.getElementById('contact-form');
const contactStatus = document.getElementById('contact-status');

fetch('/api/contact/status')
  .then(response => response.ok ? response.json() : null)
  .then(status => {
    if (status && !status.smtpConfigured) {
      contactStatus.hidden = false;
      contactStatus.className = 'contact-status error';
      contactStatus.textContent = 'Serveri nuk ka App Password SMTP të konfiguruar; email-i nuk mund të dërgohet ende.';
    }
  })
  .catch(() => {});

contactForm?.addEventListener('submit', async event => {
  event.preventDefault();
  const submitButton = contactForm.querySelector('button[type="submit"]');
  const originalText = submitButton.textContent;
  submitButton.disabled = true;
  submitButton.textContent = 'Duke dërguar...';
  contactStatus.hidden = false;
  contactStatus.className = 'contact-status';
  contactStatus.textContent = 'Mesazhi po dërgohet.';

  try {
    const response = await fetch(contactForm.action, {
      method: 'POST',
      body: new FormData(contactForm),
      headers: { Accept: 'application/json' }
    });
    const result = await response.json();
    if (!response.ok) throw new Error(result.message || 'Mesazhi nuk u dërgua.');

    contactForm.reset();
    contactStatus.classList.add('success');
    contactStatus.textContent = result.message;
  } catch (error) {
    contactStatus.classList.add('error');
    contactStatus.textContent = error.message || 'Nuk u lidh me serverin. Provo përsëri.';
  } finally {
    submitButton.disabled = false;
    submitButton.textContent = originalText;
  }
});
