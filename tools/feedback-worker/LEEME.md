# Buzón de sugerencias de OrbitIt (Cloudflare Worker)

Recibe los mensajes del formulario de OrbitIt (editor › App › Sugerencias) y los publica en un canal de Discord. La URL del webhook es un secreto del Worker: nunca va dentro de la extensión.

## Desplegar

1. En Discord: Ajustes del canal › Integraciones › Webhooks › Nuevo webhook › Copiar URL.
2. En esta carpeta, con Node instalado:
   - `npx wrangler login` (abre el navegador para entrar en Cloudflare)
   - `npx wrangler secret put DISCORD_WEBHOOK_URL` (pega la URL del paso 1)
   - `npx wrangler deploy`
3. Wrangler muestra la dirección, por ejemplo `https://orbitit-feedback.<tu-subdominio>.workers.dev`.
   Pon `https://…workers.dev/v1/feedback` en `desarrollo/cep/shared/services.json` › `feedback.endpoint`.

Mientras `feedback.endpoint` esté vacío, el formulario avisa de que el buzón no está disponible y ofrece Discord y Telegram.
