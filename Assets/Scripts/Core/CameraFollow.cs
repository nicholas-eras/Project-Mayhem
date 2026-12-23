using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using System.Linq;
using System.Collections.Generic;

public class CameraFollow : MonoBehaviour
{
    [Header("Referências")]
    [Tooltip("Arraste o objeto do Jogador para este campo.")]
    public Transform target; // Vamos manter público para debug, mas usaremos o método abaixo
    [Tooltip("Arraste o marcador do canto inferior esquerdo do mapa.")]
    public Transform minBounds; 
    [Tooltip("Arraste o marcador do canto superior direito do mapa.")]
    public Transform maxBounds; 

    [Header("Configuração")]
    [Tooltip("Quão suave será o movimento da câmera. Valores menores = mais lento e suave.")]
    [Range(0.01f, 1.0f)]
    public float smoothSpeed = 0.125f;
    
    [Header("Espectador (após a morte)")]
    [SerializeField] private float freeCameraSpeed = 10f;

    private float halfHeight;
    private float halfWidth;
    private Camera cam;

    // --- ESPECTADOR ---
    private Transform ownTarget; // O jogador local; 'target' pode apontar para um aliado
    private bool isSpectating;
    private bool isFreeCamera;
    private bool isDragging;
    private Vector3 lastDragPosition;
    private GameObject spectatorUI;
    private Text spectatorLabel;

    void Start()
    {
        cam = GetComponent<Camera>();
        halfHeight = cam.orthographicSize;
        halfWidth = halfHeight * cam.aspect;
        if (ownTarget == null) ownTarget = target;
    }
    
    // --- NOVO MÉTODO PÚBLICO ---
    /// <summary>
    /// Chamado pelo PlayerSpawner para dizer à câmera quem seguir.
    /// </summary>
    public void AssignTarget(Transform newTarget)
    {
        target = newTarget;
        ownTarget = newTarget;
    }
    // --- FIM DO NOVO MÉTODO ---

    void LateUpdate()
    {
        UpdateSpectator();

        if (isFreeCamera)
        {
            MoveFreeCamera();
            return;
        }

        // MODIFICADO: Adicionada checagem para target (pois ele começa nulo)
        if (target == null)
        {
            // Se o jogador morrer e for destruído, ou ainda não foi assignado
            return; 
        }
        
        if (minBounds == null || maxBounds == null)
        {
            Debug.LogWarning("Limites da câmera (MinBounds/MaxBounds) não configurados!");
            FollowWithoutBounds(); // Segue o jogador sem limites
            return;
        }

        // 1. CALCULAR A POSIÇÃO IDEAL
        Vector3 desiredPosition = new Vector3(target.position.x, target.position.y, transform.position.z);
        Vector3 smoothedPosition = Vector3.Lerp(transform.position, desiredPosition, smoothSpeed);
        
        // 2. APLICAR OS LIMITES (Clamping)
        float clampedX = Mathf.Clamp(smoothedPosition.x, minBounds.position.x + halfWidth, maxBounds.position.x - halfWidth);
        float clampedY = Mathf.Clamp(smoothedPosition.y, minBounds.position.y + halfHeight, maxBounds.position.y - halfHeight);

        // 3. APLICAR A POSIÇÃO FINAL E SEGURA
        transform.position = new Vector3(clampedX, clampedY, transform.position.z);
    }

    // --- NOVO MÉTODO DE FALLBACK ---
    /// <summary>
    /// Método de emergência para seguir o jogador se os limites não estiverem definidos.
    /// </summary>
    private void FollowWithoutBounds()
    {
        Vector3 desiredPosition = new Vector3(target.position.x, target.position.y, transform.position.z);
        Vector3 smoothedPosition = Vector3.Lerp(transform.position, desiredPosition, smoothSpeed);
        transform.position = smoothedPosition;
    }

    // --- ESPECTADOR ---
    // Controle e tiro já param na morte: HealthSystem.Die desativa o objeto (e as armas, que são filhas).

    private void UpdateSpectator()
    {
        bool isDead = ownTarget != null && !ownTarget.gameObject.activeInHierarchy;

        if (isDead != isSpectating)
        {
            isSpectating = isDead;
            isFreeCamera = false;
            isDragging = false;

            if (isDead) CycleAlly(1);
            else target = ownTarget; // Reviveu (nova onda ou retry)
        }

        // Escondido na loja, no pause e nas telas de fim de jogo
        bool canControl = isSpectating && Time.timeScale > 0f && !PauseMenu.IsOpen;
        if (canControl && spectatorUI == null) CreateSpectatorUI();
        if (spectatorUI != null) spectatorUI.SetActive(canControl);
        if (!canControl)
        {
            isDragging = false;
            return;
        }

        if (Input.GetKeyDown(KeyCode.Q)) CycleAlly(-1);
        if (Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.Tab)) CycleAlly(1);
        if (Input.GetKeyDown(KeyCode.F)) ToggleFreeCamera();

        // O aliado observado morreu
        if (!isFreeCamera && (target == null || !target.gameObject.activeInHierarchy)) CycleAlly(1);

        spectatorLabel.text = isFreeCamera
            ? "Câmera livre: WASD ou arraste. Q/E: aliados"
            : $"Observando {target.name}. Q/E: trocar, F: câmera livre";
    }

    /// <summary>
    /// Passa para o próximo aliado vivo. Sem aliados, entra em câmera livre.
    /// </summary>
    private void CycleAlly(int step)
    {
        // FindObjectsOfType ignora objetos desativados, ou seja, os mortos
        Transform[] allies = FindObjectsOfType<AgentManager>()
            .Where(a => a.transform != ownTarget)
            .Where(a => a.TryGetComponent(out HealthSystem health) && health.CurrentHealth > 0)
            .OrderBy(a => a.GetInstanceID()) // Ordem estável para o ciclo
            .Select(a => a.transform)
            .ToArray();

        if (allies.Length == 0)
        {
            isFreeCamera = true;
            return;
        }

        int current = System.Array.IndexOf(allies, target);
        int next = current < 0 ? 0 : (current + step + allies.Length) % allies.Length;
        target = allies[next];
        isFreeCamera = false;
    }

    private void ToggleFreeCamera()
    {
        if (isFreeCamera) CycleAlly(1);
        else isFreeCamera = true;
    }

    private void MoveFreeCamera()
    {
        if (!isSpectating || Time.timeScale == 0f || PauseMenu.IsOpen) return;

        Vector3 move = new Vector3(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"), 0f);
        Vector3 position = transform.position + move.normalized * (freeCameraSpeed * Time.deltaTime);

        // Arrasto com mouse ou dedo (o toque simula o mouse), exceto se começar em cima de um botão
        if (Input.GetMouseButtonDown(0))
        {
            isDragging = !IsPointerOverButton();
            lastDragPosition = Input.mousePosition;
        }
        else if (isDragging && Input.GetMouseButton(0))
        {
            Vector3 delta = Input.mousePosition - lastDragPosition;
            position -= delta * (halfHeight * 2f / Screen.height);
            lastDragPosition = Input.mousePosition;
        }
        else
        {
            isDragging = false;
        }

        position.z = transform.position.z;
        if (minBounds != null && maxBounds != null)
        {
            position.x = Mathf.Clamp(position.x, minBounds.position.x + halfWidth, maxBounds.position.x - halfWidth);
            position.y = Mathf.Clamp(position.y, minBounds.position.y + halfHeight, maxBounds.position.y - halfHeight);
        }
        transform.position = position;
    }

    // Só botões contam: a área invisível do joystick cobre boa parte da tela
    private bool IsPointerOverButton()
    {
        if (EventSystem.current == null) return false;

        var pointer = new PointerEventData(EventSystem.current) { position = Input.mousePosition };
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(pointer, hits);
        return hits.Count > 0 && hits[0].gameObject.GetComponentInParent<Button>() != null;
    }

    private void CreateSpectatorUI()
    {
        spectatorUI = RuntimeUI.CreateCanvas("SpectatorCanvas", 900, transform);
        Transform canvas = spectatorUI.transform;
        var bottom = new Vector2(0.5f, 0f);

        spectatorLabel = RuntimeUI.CreateText(canvas, "", bottom, new Vector2(0, 70), new Vector2(700, 30));
        RuntimeUI.CreateButton(canvas, "<", bottom, new Vector2(-130, 15), new Vector2(60, 44), () => CycleAlly(-1));
        RuntimeUI.CreateButton(canvas, "Câmera livre", bottom, new Vector2(0, 15), new Vector2(180, 44), ToggleFreeCamera);
        RuntimeUI.CreateButton(canvas, ">", bottom, new Vector2(130, 15), new Vector2(60, 44), () => CycleAlly(1));
    }

    // (Opcional, mas MUITO útil) Desenha os limites da câmera na Scene View para facilitar o debug
    void OnDrawGizmosSelected()
    {
        if (minBounds == null || maxBounds == null) return;
        
        Gizmos.color = Color.green;
        float camHeight = GetComponent<Camera>().orthographicSize * 2;
        float camWidth = camHeight * GetComponent<Camera>().aspect;

        // Desenha um retângulo mostrando a área exata onde o centro da câmera pode se mover
        Vector3 center = (minBounds.position + maxBounds.position) / 2f;
        Vector3 size = new Vector3(maxBounds.position.x - minBounds.position.x - camWidth, maxBounds.position.y - minBounds.position.y - camHeight, 0);
        Gizmos.DrawWireCube(center, size);
    }
}