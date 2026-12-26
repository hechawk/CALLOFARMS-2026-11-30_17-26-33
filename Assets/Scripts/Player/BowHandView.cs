using UnityEngine;

// On the held item of the hand that pulls the string: the arrow, or the dagger while stabbing.
// The arrow points along Y, with the end that goes on the string at the centre of the prefab.
public class BowHandView : MonoBehaviour
{
    [SerializeField] private GameObject arrow;
    [SerializeField] private GameObject dagger;

    public void Show(bool showArrow, bool showDagger)
    {
        if (arrow.activeSelf != showArrow) arrow.SetActive(showArrow);
        if (dagger.activeSelf != showDagger) dagger.SetActive(showDagger);
    }
}
